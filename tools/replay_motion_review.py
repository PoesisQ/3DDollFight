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
            if any(j["status"] for j in joints):
                packet["bodies"] = [dict(id=int(rows[0]["id"]), status=2, joints=joints)]
            yield elapsed, 7001 + slot, packet


def optical_points(p):
    # CMU canonical +X is anatomical left, +Z faces the opponent. The Astra
    # body wire uses +X from image left to right and +Z away from the lens.
    pose = p * [-1, 1, -1] + [0, -0.90, 2.28]
    mapped = pose[[4, 2, 5, 6, 7, 8, 9, 10, 1, 0, 11, 12, 13, 15, 16, 17, 7, 10, 3]].copy()
    mapped[1] = (pose[5] + pose[8]) / 2
    for hand, elbow, wrist in ((4, 3, 16), (7, 6, 17)):
        line = mapped[wrist] - mapped[elbow]
        mapped[hand] += line / max(0.001, np.linalg.norm(line)) * 0.065
    return mapped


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
    parser.add_argument(
        "--session", type=Path, help="Replay a dual-camera Record Motion Session directory"
    )
    for slot in (1, 2):
        parser.add_argument(
            f"--p{slot}", type=Path, default=ROOT / f"tools/hand_tracking/P{slot}-joints.csv"
        )
    args = parser.parse_args()
    packets = session_packets(args.session) if args.session else schedule([args.p1, args.p2])
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
        start = time.perf_counter()
        for t, port, payload in packets:
            time.sleep(max(0, start + t - time.perf_counter()))
            sender.sendto(payload, ("127.0.0.1", port))


if __name__ == "__main__":
    main()
