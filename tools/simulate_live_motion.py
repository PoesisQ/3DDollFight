"""Send deterministic Astra and hand fixtures to the local Unity Play session."""

from __future__ import annotations

import argparse
import json
import math
import socket
import time
import uuid

FPS = 30
DURATION = 30
BASIS = (1, 0, 0, 0, 1, 0, 0, 0, 1)


def ease(t: float) -> float:
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def pulse(t: float, at: float, attack: float, release: float) -> float:
    return ease((t - at) / attack) * (1.0 - ease((t - at - attack) / release))


def step_pose(t: float, at: float, duration: float, travel: float) -> tuple[float, float]:
    phase = (t - at) / duration
    return travel * ease(phase), 0.095 * max(
        0.0, math.sin(math.pi * phase)
    ) if 0 < phase < 1 else 0.0


def points(t: float, player: int) -> tuple[list[tuple], set[int], tuple | None]:
    """One 19-point sample in metres: x right, y up, positive z away from the camera."""
    guard = ease((t - 1.40) / 0.52)
    crouch = 0.29 * pulse(t, 2.38, 0.55, 0.85)
    jump = 0.16 * pulse(t, 20.0 + player * 0.25, 0.22, 0.24)
    turn = 0.27 * pulse(t, 6.28 if player == 0 else 8.08, 0.22, 0.28)
    advance = 0.70 if player == 0 else 0.65
    hips_z = 2.28 - advance * ease((t - 4.0) / 1.58) + advance * ease((t - 16.02) / 1.55)
    sway = (0.018 if player == 0 else -0.018) * math.sin(t * 2.2) * guard
    drift = 0.17 * pulse(t, 10.02, 0.65, 1.0) if player else 0.0
    lateral = (0.22 if player else -0.24) * ease((t - 27.4) / 1.30)
    hip_y = -crouch + jump
    chest_z = hips_z - 0.18 * crouch
    stance = [
        (lateral + sway, 0.72 + hip_y, chest_z - 0.24 * crouch),
        (lateral + sway, 0.49 + hip_y, chest_z),
        (lateral + sway - 0.20, 0.49 + hip_y, chest_z - turn * 0.36),
        (0, 0, 0),
        (0, 0, 0),
        (lateral + sway + 0.20, 0.49 + hip_y, chest_z + turn * 0.36),
        (0, 0, 0),
        (0, 0, 0),
        (lateral + sway * 0.5, 0.25 + hip_y, hips_z - 0.07 * crouch),
        (lateral + sway * 0.3 + drift * 0.72, hip_y, hips_z),
        (0, 0, 0),
        (0, 0, 0),
        (0, 0, 0),
        (0, 0, 0),
        (0, 0, 0),
        (0, 0, 0),
        (0, 0, 0),
        (0, 0, 0),
        (lateral + sway, 0.56 + hip_y, chest_z - 0.06 * crouch),
    ]
    absent = set()
    wrist_proxy = None
    for side, sign in enumerate((-1, 1)):
        shoulder, elbow, hand, wrist = 2 + side * 3, 3 + side * 3, 4 + side * 3, 16 + side
        sx, sy, sz = stance[shoulder]
        stance[elbow] = (sx + sign * (0.29 - 0.16 * guard), sy - 0.25 * guard, sz - 0.03 * guard)
        x, y, z = sx + sign * (0.59 - 0.44 * guard), sy - 0.10 * guard, sz - 0.205 * guard
        if player == 0 and side == 0:
            straight = (
                pulse(t, 6.31, 0.20, 0.32)
                + pulse(t, 18.61, 0.20, 0.32)
                + pulse(t, 23.0, 0.23, 0.37)
            )
            x -= sign * 0.065 * straight
            y += 0.065 * straight
            z -= 0.36 * straight
            if 6.31 <= t < 6.65:
                absent.update((elbow, wrist, hand))
                wrist_proxy = (x, y, z)
        if player == 1 and side == 1:
            swing = pulse(t, 8.09, 0.22, 0.34)
            x -= sign * 0.32 * swing
            y += 0.11 * swing
            z -= 0.042 * swing
            if 8.08 <= t < 8.42:
                absent.add(elbow)
        stance[wrist] = (x, y, z)
        stance[hand] = (x + sign * 0.075 * (1 - guard), y, z - 0.075 * guard)
        hip, knee, ankle = 10 + side * 3, 11 + side * 3, 12 + side * 3
        first, lift1 = step_pose(t, 3.94 + side * 0.30, 0.50, advance * 0.5)
        second, lift2 = step_pose(t, 4.68 + side * 0.30, 0.50, advance * 0.5)
        back, lift3 = step_pose(t, 15.93 + (1 - side) * 0.30, 0.54, advance * 0.5)
        back2, lift4 = step_pose(t, 16.70 + (1 - side) * 0.30, 0.54, advance * 0.5)
        sidestep, lift5 = step_pose(
            t, 27.42 + abs(player - side) * 0.50, 0.53, 0.22 if player else -0.24
        )
        ax = sign * 0.151 + drift + sidestep
        az = 2.28 - first - second + back + back2 + sign * guard * 0.085
        ay = -0.85 + jump + lift1 + lift2 + lift3 + lift4 + lift5
        if (player == 0 and side == 1) or (player == 1 and side == 0):
            at = 12.65 if player == 0 else 10.86
            chamber = pulse(t, at, 0.22, 0.48)
            strike = pulse(t, at + 0.19, 0.19, 0.30)
            ay += 0.29 * chamber + 0.20 * strike
            ax += sign * (0.09 * chamber + (0.43 if player == 0 else 0.045) * strike)
            az -= 0.07 * chamber + (0.11 if player == 0 else 0.50) * strike
        hx = sign * 0.128 + lateral + sway * 0.4 + drift * 0.72
        hz = hips_z + sign * turn * 0.18
        stance[hip] = (hx, hip_y - 0.025, hz)
        stance[knee] = (
            (hx + ax) * 0.5,
            (hip_y - 0.025 + ay) * 0.5,
            (hz + az) * 0.5 - 0.08 - 0.52 * crouch,
        )
        stance[ankle] = (ax, ay, az)

    if player == 1 and 2.96 <= t < 3.00:
        stance[12] = (0.12, -0.44, 2.49)
        stance[0] = (0.05, stance[0][1], stance[0][2] + 0.39)
    if 3.02 <= t < 3.17:
        absent.update((11, 12, 18))
    if 22.0 <= t < 22.4:
        absent.update((3, 4, 16))  # No hand packet and no prepared strike.
    if player == 0 and 22.56 <= t < 23.62:
        absent.update((3, 4, 16))
        wrist_proxy = stance[16]
    return stance, absent, wrist_proxy


def body_packet(
    session: str, index: int, stance: list[tuple], absent: set[int], visible: bool
) -> dict:
    joints = [
        {
            "type": i,
            "status": 0 if i in absent else 2,
            "position": dict(zip("xyz", (round(n * 1000, 2) for n in point), strict=True)),
            "orientation": BASIS,
        }
        for i, point in enumerate(stance)
    ]
    return {
        "version": 1,
        "session": session,
        "sequence": index,
        "sourceFrame": index,
        "timestampMs": round(index * 1000 / FPS),
        "simulated": True,
        "units": "mm",
        "bodies": [{"id": 1, "status": 2, "joints": joints}] if visible else [],
    }


def hand_packet(session: str, index: int, wrist: tuple, shoulder_z: float | None) -> dict:
    # Hand-local landmarks in wire scale. A closed fist also carries curl values.
    local = [0, 0, 0]
    for finger in range(5):
        for segment in range(4):
            local.extend(((finger - 2) * 0.22, 0.36 + segment * 0.07, segment * 0.11))
    hand = {
        "side": "Left",
        "gesture": "fist",
        "confidence": 0.95,
        "scaleMm": 74,
        "joints": local,
        "basis": BASIS,
        "curls": [0.83] * 15,
        "wrist": [round(n * 1000, 2) for n in wrist],
    }
    if shoulder_z is not None:
        # Recreate the colour sender's projection at shoulder depth. It has
        # the correct 2D ray but no measured wrist depth in this exercise.
        scale = shoulder_z / wrist[2]
        hand["wrist"] = [round(n * scale * 1000, 2) for n in wrist]
        hand["estimatedDepth"] = True
        hand["palmSpan"] = [20 * scale, 27 * scale]
    return {
        "version": 4,
        "session": session,
        "sequence": index,
        "timestampMs": round(index * 1000 / FPS),
        "hands": [hand],
    }


def run(body_port: int, hand_port: int) -> None:
    session = "live-motion-fixture-" + uuid.uuid4().hex[:10]
    start = time.perf_counter()
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
        for index in range(FPS * DURATION):
            t = index / FPS
            time.sleep(max(0, start + t - time.perf_counter()))
            for player in range(2):
                stance, absent, proxy = points(t, player)
                if proxy is not None:
                    message = hand_packet(
                        session, index, proxy, stance[2][2] if t >= 22.56 else None
                    )
                    sender.sendto(
                        json.dumps(message, separators=(",", ":")).encode(),
                        ("127.0.0.1", hand_port + player * 10),
                    )
                visible = not (13.8 <= t < 14.53 or 24.48 <= t < 27.04)
                message = body_packet(session, index, stance, absent, visible)
                sender.sendto(
                    json.dumps(message, separators=(",", ":")).encode(),
                    ("127.0.0.1", body_port + player),
                )


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--body-port", default=7001, type=int, help="First of two consecutive skeleton ports"
    )
    parser.add_argument(
        "--hand-port", default=7011, type=int, help="First hand port; the second is 10 higher"
    )
    args = parser.parse_args()
    run(args.body_port, args.hand_port)


if __name__ == "__main__":
    main()
