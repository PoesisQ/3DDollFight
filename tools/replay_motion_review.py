"""Replay recorded Astra joints, CMU motion and a controlled occlusion case on loopback."""

import argparse
import csv
import json
import math
import socket
import time
from itertools import groupby
from pathlib import Path

import numpy as np
from hand_tracking.motion_packets import session_packets
from simulate_live_motion import BASIS, FPS, body_packet, hand_packet, points

from dollfight.transitions import normalized_clip

ROOT = Path(__file__).resolve().parents[1]


def recorded(path, slot):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        groups = groupby(csv.DictReader(stream), key=lambda row: float(row["t"]))
        first = None
        for stamp, rows in groups:
            rows = list(rows)
            if len(rows) != 19:
                raise ValueError(f"Incomplete frame at {stamp} in {path}")
            if first is None:
                first = stamp
            elapsed = stamp - first
            joints = [
                dict(
                    type=int(row["type"]),
                    status=int(row["status"]),
                    position={axis: float(row[axis]) for axis in "xyz"},
                    orientation=BASIS,
                )
                for row in rows
            ]
            packet = body_packet("astra-recording", 0, [], set(), False)
            packet["jointSides"] = rows[0].get("jointSides") or "astraSdk"
            packet["simulated"] = False
            if any(j["status"] for j in joints):
                packet["bodies"] = [dict(id=int(rows[0]["id"]), status=2, joints=joints)]
            yield elapsed, 7001 + slot, packet


def body_joints(pose):
    mapped = pose[[4, 2, 5, 6, 7, 8, 9, 10, 1, 0, 11, 12, 13, 15, 16, 17, 7, 10, 3]].copy()
    mapped[1] = (pose[5] + pose[8]) / 2
    for hand, elbow, wrist in ((4, 3, 16), (7, 6, 17)):
        line = mapped[wrist] - mapped[elbow]
        mapped[hand] += line / max(0.001, np.linalg.norm(line)) * 0.065
    return mapped


def optical_points(p):
    return body_joints(p * [-1, 1, -1] + [0, -0.90, 2.28])


def foundation_frames():
    """Unlabelled optical poses and two controlled, fixed-length low foot lifts at 30 Hz."""

    def load(name):
        return np.asarray(json.loads((ROOT / f"data/samples/{name}.json").read_text())["points"])

    def ramp(t):
        x = np.clip(t, 0, 1)
        return x * x * (3 - 2 * x)

    guard = load("cmu_guard")
    turn = load("cmu_strafe")[110:218].copy()
    turn += guard[0, 0] - turn[0, 0]
    turn[:, :, 1] += guard[0, 17, 1] - turn[0, 17, 1]
    neutral = guard[0]
    calibration = neutral.copy()
    for shoulder, sign in ((5, 1), (8, -1)):
        for bone in (shoulder + 1, shoulder + 2):
            span = np.linalg.norm(neutral[bone] - neutral[bone - 1])
            calibration[bone] = calibration[bone - 1] + np.array([sign * span, 0, 0])

    for n in range(24 * FPS):
        t = n / FPS
        if t < 2:
            pose = calibration + ramp((t - 1.2) / 0.6) * (neutral - calibration)
        elif t < 6.6:
            pose = guard[min(len(guard) - 1, round((t - 2) * FPS))].copy()
        elif t < 7.6:
            pose = guard[-1] + ramp(t - 6.6) * (neutral - guard[-1])
        elif t < 16.3:
            pose = neutral.copy()
            for side, start in ((1, 8.2), (0, 12.1)):
                weight = ramp((t - start) / 0.70) * (1 - ramp((t - start - 1.75) / 0.72))
                if weight == 0:
                    continue
                # First transfer the pelvis towards the supporting shoe, then
                # lift the other ankle straight up. Solve both knees using the
                # performer's own segment lengths, with the opposite sole fixed.
                lift = ramp((t - start - 0.28) / 0.52) * (1 - ramp((t - start - 1.67) / 0.58))
                pose += np.array([(0.073 if side else -0.073) * weight, -0.020 * weight, 0])
                for leg in range(2):
                    hip = 11 + 4 * leg
                    a = pose[hip]
                    foot = neutral[hip + 2] + np.array([0, 0.13 * lift if side == leg else 0, 0])
                    vector = foot - a
                    distance = np.linalg.norm(vector)
                    axis = vector / distance
                    upper, lower = np.linalg.norm(np.diff(neutral[hip : hip + 3], axis=0), axis=1)
                    span = min(distance, upper + lower - 0.00001)
                    along = (upper**2 - lower**2 + span**2) / (2 * span)
                    pole = np.array([0, 0, 1.0]) - axis * axis[2]
                    pose[hip + 1] = (
                        a
                        + along * axis
                        + pole / np.linalg.norm(pole) * np.sqrt(max(0, upper**2 - along**2))
                    )
                    pose[hip + 2] = foot
        elif t < 17.5:
            pose = neutral + ramp((t - 16.3) / 0.95) * (turn[0] - neutral)
        else:
            pose = turn[min(len(turn) - 1, round((t - 17.5) * FPS))]
        yield pose


def ground_frames():
    """A measured forward jump, forward walk and backwalk with their original root travel."""

    def load(name):
        data = json.loads((ROOT / f"data/samples/{name}.json").read_text(encoding="utf-8"))
        return np.array(data["points"])

    jump = load("validation/cmu_forward_jump")
    walking, returning = load("cmu_walk")[15:89], load("cmu_backwalk")[215:292]
    # Translate whole takes between the separate evaluations. Within each take
    # the performer retains their measured shoe contacts and pelvis trajectory.
    home = jump[0]
    walking = walking + home[0] - walking[0, 0]
    returning = returning + walking[-1, 0] - returning[0, 0]
    calibration = home.copy()
    for shoulder, sign in ((5, 1), (8, -1)):
        for j in (shoulder + 1, shoulder + 2):
            calibration[j] = calibration[j - 1] + [
                sign * np.linalg.norm(home[j] - home[j - 1]),
                0,
                0,
            ]

    def join(a, b, u):
        w = np.clip(u, 0, 1)
        return a + (b - a) * w * w * (3 - 2 * w)

    for n in range(15 * FPS):
        t = n / FPS
        if t < 3:
            yield join(calibration, home, (t - 1.2) / 0.6)
        elif t < 6:
            yield jump[min(n - 3 * FPS, len(jump) - 1)]
        elif t < 8:
            yield join(jump[-1], walking[0], (t - 6) / 1.6)
        elif t < 11:
            yield walking[min(n - 8 * FPS, len(walking) - 1)]
        elif t < 12:
            yield join(walking[-1], returning[0], t - 11)
        else:
            yield returning[min(n - 12 * FPS, len(returning) - 1)]


def kick_direction_check():
    """Two further CMU repetitions, with an ideal 15 Hz colour projection and 30 Hz depth."""

    def trial(name, start, end):
        data = json.loads((ROOT / f"data/samples/{name}.json").read_text(encoding="utf-8"))
        return np.asarray(data["points"])[round(start * FPS) : round(end * FPS)]

    front = trial("cmu_front_kick", 6.0, 7.65)
    side = trial("cmu_side_kick", 6.5, 8.35)
    neutral = next(ground_frames())
    packets = []
    for n in range(10 * FPS):
        start, take = (3, front) if n < 6 * FPS else (7, side)
        frame = np.clip(n - start * FPS, 0, len(take) - 1)
        w = np.clip((n / FPS - start + 0.65) / 0.50, 0, 1)
        pose = take[frame] + neutral[0] - take[0, 0]
        base = neutral if start == 3 else front[-1] + neutral[0] - front[0, 0]
        pose = base + (pose - base) * w * w * (3 - 2 * w)
        joints = body_joints(pose * [1, 1, -1] + [0, -0.90, 2.28])
        body = body_packet("kick-direction", n, joints, set(), True)
        body["jointSides"] = "anatomical"
        raw = json.dumps(body, separators=(",", ":")).encode()
        for port in (7001, 7002):
            packets.append((n / FPS, port, raw))
        if n % 2:
            continue
        chain = joints[[2, 5, 3, 6, 16, 17, 10, 13, 11, 14, 12, 15]]
        uv = np.column_stack(
            (0.5 + 0.77 * chain[:, 0] / chain[:, 2], 0.5 - chain[:, 1] / chain[:, 2])
        )
        optical = dict(
            bodyId=1,
            capturedMs=body["timestampMs"],
            points=(chain - chain[[6, 7]].mean(0)).round(5).flatten().tolist(),
            score=[1.0] * 12,
            ankleUV=uv[10:].flatten().tolist(),
        )
        hand = dict(
            version=4,
            session="kick-direction",
            sequence=n,
            timestampMs=body["timestampMs"],
            hands=[],
            pose=optical,
        )
        raw = json.dumps(hand, separators=(",", ":")).encode()
        for port in (7011, 7021):
            packets.append((n / FPS, port, raw))
    return packets


def foundation_check(frames=None, session="foundation"):
    packets = []
    for n, pose in enumerate(foundation_frames() if frames is None else frames):
        joints = body_joints(pose * [1, 1, -1] + [0, -0.90, 2.28])
        packet = body_packet(session, n, joints, set(), True)
        packet["jointSides"] = "anatomical"
        payload = json.dumps(packet, separators=(",", ":")).encode()
        for port in (7001, 7002):
            packets.append((n / FPS, port, payload))
    return packets


def motion_quality_check(*, hand_shapes=False):
    """Replay an uninterrupted three-beat phrase, walking, and a noisy stationary pose."""
    boxing, _ = normalized_clip("cmu_boxing")
    walk, _ = normalized_clip("cmu_walk")
    backwards, _ = normalized_clip("cmu_backwalk")
    # These takes retain both limbs' measured timing. There are no move labels
    # or contact flags in the packets sent to the game.
    phrase = boxing[222:278]  # 14_01, 7.40–9.23 seconds
    origin = np.array([0.0, 0.0, 2.28])

    def take(clip, view):
        return np.array([body_joints((p - clip[0, 0]) @ view + origin) for p in clip])

    packets = []
    for slot, walking in enumerate((walk[23:103], backwards[226:306])):
        neutral = np.asarray(points(0, slot)[0]) * [-1, 1, 1]
        yaw = np.deg2rad(17 if slot else 0)
        c, s = np.cos(yaw), np.sin(yaw)
        view = np.array([[c, 0, s], [0, 1, 0], [s, 0, -c]])

        punches, steps = take(phrase, view), take(walking, view)
        rest = punches[0]
        for n in range(24 * FPS):
            t = n / FPS
            motion = rest.copy()
            hidden = set()
            if t < 2.0:
                weight = np.clip((t - 1.4) / 0.5, 0, 1)
                motion = neutral + (rest - neutral) * weight * weight * (3 - 2 * weight)
            for start in (3.0, 8.0):
                phase = t - start
                if 0 <= phase < len(punches) / FPS:
                    motion = punches[min(len(punches) - 1, round(phase * FPS))].copy()
                    if start == 8.0 and 0.36 <= phase < 1.35:
                        hidden = {3, 6}
                elif len(punches) / FPS <= phase < 2.5:
                    w = np.clip((phase - len(punches) / FPS) / 0.63, 0, 1)
                    motion = punches[-1] + (rest - punches[-1]) * w * w * (3 - 2 * w)
            if 12 <= t < 18:
                index = int(np.clip(round((t - 13) * FPS), 0, len(steps) - 1))
                w = min(1.0, t - 12, 18 - t)
                motion = rest + (steps[index] - rest) * w * w * (3 - 2 * w)
            if 18 <= t < 23:
                # Paired palms/wrists move together. The underlying person is
                # stationary, so rendered motion here measures noise rejection.
                for j in (3, 6, 11, 12, 14, 15, 16, 17):
                    offset = np.sin(n * np.array([1.25, 1.83, 0.95]) + j) * 0.018
                    motion[j] += offset
                    if j in (16, 17):
                        motion[4 if j == 16 else 7] += offset
            packet = body_packet("motion-quality", n, motion, hidden, True)
            packet["jointSides"] = "anatomical"
            if hand_shapes:
                # P1 opens both palms for the first phrase, P2 closes them. Before
                # the second phrase both open and then lose optical hand tracking.
                open_palm = slot == 0 or t >= 6.5
                entries = [
                    {
                        "side": side,
                        "confidence": 0.95,
                        "curls": [0.12 if open_palm else 0.82] * 15,
                        "gesture": "open" if open_palm else "fist",
                    }
                    for side in ("Left", "Right")
                ]
                if t >= 7.4:
                    for entry in entries:
                        entry["held" if slot == 0 else "stale"] = True
                hands = {
                    "version": 1,
                    "session": "hand-shapes",
                    "jointSides": "anatomical",
                    "sequence": n,
                    "timestampMs": packet["timestampMs"],
                    "hands": entries,
                }
                packets.append((t, 7011 + slot * 10, json.dumps(hands).encode()))
            packets.append((t, 7001 + slot, json.dumps(packet, separators=(",", ":")).encode()))
    return sorted(packets, key=lambda e: e[0])


def compound_check():
    """Repeat two measured performances, then blank the body and try footwork alone."""
    boxing, _ = normalized_clip("cmu_boxing")
    packets = []
    # P1 uses a different right-handed performance from the runtime clip.
    # The left wrist stays compact while the left shoe passes the right one.
    for slot, peak in enumerate((21.73, 5.07)):
        side = 1 - slot
        i = round(peak * FPS)
        ray = boxing[i, 7 + 3 * side] - boxing[i, 5 + 3 * side]
        ray[1] = 0
        forward = ray / np.linalg.norm(ray)
        right = np.cross([0, 1, 0], forward)
        begin = i - 34
        origin = boxing[begin, 0].copy()
        source = boxing[begin : i + 21].copy()
        # Camera X points to the image right, Z away from its lens. Use one
        # fixed camera basis and one metric origin for the complete take.
        source -= origin
        source = source @ np.stack((right, [0, 1, 0], -forward), axis=1)
        source += [0, 0, 2.4]
        tpose = np.asarray(points(0, slot)[0]) * [-1, 1, 1]

        for n in range(15 * FPS):
            t = n / FPS
            cycle = 0 if t < 5 else 1 if t < 10 else 2
            phase = t - 5 * cycle
            sample = min(len(source) - 1, max(0, round((phase - 2.4) * FPS)))
            body = body_joints(source[sample])
            blend = np.clip((phase - 1.45) / 0.5, 0, 1)
            if cycle == 2:
                rest = body_joints(source[0])
                for shoulder, elbow, palm, wrist in ((2, 3, 4, 16), (5, 6, 7, 17)):
                    body[[elbow, palm, wrist]] = (
                        body[shoulder] + rest[[elbow, palm, wrist]] - rest[shoulder]
                    )
            body = tpose + (body - tpose) * (blend * blend * (3 - 2 * blend))
            visible = phase < 4.45
            joints = set()
            if cycle == 1 and 3.37 <= phase <= 3.77:
                joints.add(3 + side * 3)  # omit the striking elbow, keep measured wrist evidence
            packet = body_packet("cmu-step-review", n, body, joints, visible)
            packet["jointSides"] = "anatomical"
            packets.append((t, 7001 + slot, json.dumps(packet, separators=(",", ":")).encode()))
    return sorted(packets, key=lambda e: e[0])


def schedule(traces):
    packets = []
    for slot, path in enumerate(traces):
        packets.extend(recorded(path, slot))
    optical_start = math.ceil(max(t for t, _, _ in packets)) + 1
    boxing, _ = normalized_clip("cmu_boxing")
    for index in range(55 * FPS):
        t = index / FPS
        for slot in range(2):
            proxy = None
            if t < 25:
                session = "optical-review"
                neutral = np.array(points(0, slot)[0])
                motion = optical_points(
                    boxing[min(len(boxing) - 1, max(0, index - 55) + (95 if slot else 0))]
                )
                blend = np.clip((t - 1.3) / 0.55, 0, 1)
                stance = neutral + (motion - neutral) * (blend * blend * (3 - 2 * blend))
                absent, visible = set(), True
            else:
                t_case = t - 25
                session = "occlusion-review"
                stance, absent, proxy = points(t_case, slot)
                visible = not (13.8 <= t_case < 14.53 or 24.48 <= t_case < 27.04)
                if proxy is not None:
                    hand = hand_packet(
                        session, index, proxy, stance[2][2] if t_case >= 22.56 else None
                    )
                    packets.append((optical_start + t, 7011 + slot * 10, hand))
            packet = body_packet(session, index, stance, absent, visible)
            if packet["bodies"]:
                packet["bodies"][0]["id"] = 2 if t < 25 else 3
            packets.append((optical_start + t, 7001 + slot, packet))
    result = []
    for index, (t, port, packet) in enumerate(sorted(packets, key=lambda item: item[0])):
        packet.update(sequence=index, timestampMs=round(t * 1000))
        result.append((t, port, json.dumps(packet, separators=(",", ":")).encode()))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument(
        "--session", type=Path, help="Replay a dual-camera Record Motion Session directory"
    )
    mode.add_argument(
        "--step-check",
        action="store_true",
        help="15 s CMU left/right step, elbow loss, and footwork-only control",
    )
    mode.add_argument(
        "--motion-check", action="store_true", help="24 s CMU sequence, elbow loss, gait and noise"
    )
    mode.add_argument(
        "--hand-check", action="store_true", help="Same CMU phrase with open, closed and held hands"
    )
    mode.add_argument(
        "--foundation-check",
        action="store_true",
        help="24 s crouch, supported lifts and a measured step-turn",
    )
    for slot in (1, 2):
        parser.add_argument(
            f"--p{slot}", type=Path, default=ROOT / f"tools/hand_tracking/P{slot}-joints.csv"
        )
    parser.add_argument(
        "--ground-check", action="store_true", help="15 s of unlabelled CMU jumping and walking"
    )
    parser.add_argument(
        "--kick-check", action="store_true", help="Two further unlabelled CMU kick repetitions"
    )
    args = parser.parse_args()
    if args.kick_check:
        packets = kick_direction_check()
    elif args.ground_check:
        packets = foundation_check(ground_frames(), "ground-contact")
    elif args.foundation_check:
        packets = foundation_check()
    elif args.motion_check or args.hand_check:
        packets = motion_quality_check(hand_shapes=args.hand_check)
    elif args.step_check:
        packets = compound_check()
    else:
        packets = session_packets(args.session) if args.session else schedule([args.p1, args.p2])
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
        start = time.perf_counter()
        for t, port, payload in packets:
            time.sleep(max(0, start + t - time.perf_counter()))
            sender.sendto(payload, ("127.0.0.1", port))


if __name__ == "__main__":
    main()
