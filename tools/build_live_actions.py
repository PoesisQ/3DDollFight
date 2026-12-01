"""Bake short CMU excerpts for the live camera intent layer, without arena travel."""

import json
from pathlib import Path

import numpy as np

from dollfight.animation_export import export_animation
from dollfight.kinematics import quaternion, rest_pose, rotation_y
from dollfight.sparring import FPS, excerpt
from dollfight.transitions import multiply, normalized_clip

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "unity/Assets/StreamingAssets/DollFight/live-actions.json"


def bake(name, side, points, rotations, begin, active, end, recovery, source, offset):
    joint = [7, 10][side] if "Kick" not in name else [13, 17][side]
    start, peak, stop = (round(t * FPS) for t in (begin, (active + end) / 2, recovery))
    aim = points[peak, joint] - points[peak, 0]
    yaw = np.arctan2(aim[0], aim[2])
    basis = rotation_y(-yaw)
    root = (points[start : stop + 1, 0] - points[start, 0]) @ basis.T
    q = rotations[start : stop + 1].copy()
    q[:, 0] = multiply(quaternion(basis), q[:, 0])
    # Root is only a brief weight shift. The real player still sets position.
    root = np.tanh(root / [0.095, 0.08, 0.095]) * [0.095, 0.08, 0.095]
    frames = [
        {"t": i / FPS, "root": r, "rotations": values}
        for i, (r, values) in enumerate(zip(root, q, strict=True))
    ]
    base = joint - 2
    arm_or_leg = points[start : stop + 1, base : joint + 1]
    lengths = np.linalg.norm(np.diff(arm_or_leg, axis=1), axis=2).sum(axis=1)
    reach = np.linalg.norm(arm_or_leg[:, 2] - arm_or_leg[:, 0], axis=1) / lengths
    duration = (stop - start) / FPS
    return {
        "move": name,
        "side": side,
        "source": source,
        "sourceStart": offset + start / FPS,
        "sourceEnd": offset + stop / FPS,
        "activeStart": active - start / FPS,
        "activeEnd": end - start / FPS,
        "duration": duration,
        "playSeconds": min(duration, 1.0 if "Kick" in name else 0.64),
        "reach": reach.round(5).tolist(),
        "frames": export_animation(
            {"frames": frames, "fps": FPS, "target_rest": rest_pose(), "name": source}
        )["frames"],
    }


def main():
    clips = []
    for name, motion, variants, offsets in (
        ("Straight", "boxing_a", (0, 0), (1.65, 1.65)),
        ("FrontKick", "front_kick", (1, 0), (3.65, 1.7)),
        ("SideKick", "side_kick", (1, 0), (10.0, 4.1)),
    ):
        for side, label in enumerate(("left", "right")):
            p, q, events = excerpt(motion, variants[side])
            event = next(action for action in events if action["action"].startswith(label))
            times = [event[k] for k in ("time_s", "active_at", "active_end", "recovery_end")]
            clips.append(bake(name, side, p, q, *times, motion, offsets[side]))
    # A bent elbow with inward wrist travel in CMU 14_01 at each selected
    # instant. These are authored hook-like excerpts, not dataset labels.
    p, q = normalized_clip("cmu_boxing")
    # Separate performances in 14_01. Over the preceding 17 frames the
    # opposite shoe advances 0.38 / 0.48 m along the extended wrist's heading.
    for side, peak in enumerate((5.07, 18.07)):
        clips.append(
            bake(
                "StepStraight",
                side,
                p,
                q,
                peak - 0.43,
                peak - 0.065,
                peak + 0.055,
                peak + 0.32,
                "CMU 14_01 / opposite-foot step",
                0,
            )
        )
    for side, peak in enumerate((19.85, 6.73)):
        clips.append(
            bake(
                "Hook",
                side,
                p,
                q,
                peak - 0.24,
                peak - 0.045,
                peak + 0.11,
                peak + 0.33,
                "cmu_boxing / bent-arm lateral sweep",
                0,
            )
        )
    # Avoid noise in diffs while retaining ample precision for local rotations.
    payload = {
        "version": "dollfight-live-actions-1",
        "clips": clips,
    }
    for clip in clips:
        for frame in clip["frames"]:
            frame["time"] = round(frame["time"], 6)
            for vector in [frame["root"], *frame["rotations"]]:
                for key in vector:
                    vector[key] = round(vector[key], 6)
    OUTPUT.write_text(
        json.dumps(payload, ensure_ascii=False, separators=(",", ":"), allow_nan=False) + "\n",
        encoding="utf-8",
        newline="\n",
    )
    print(f"Wrote {len(clips)} live action clips to {OUTPUT}")


if __name__ == "__main__":
    main()
