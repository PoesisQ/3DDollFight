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
    ray = (arm_or_leg[:, 2] - arm_or_leg[:, 0]) / lengths[:, None]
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
        "speed": np.linalg.norm(np.gradient(ray, axis=0) * FPS, axis=1).round(4).tolist(),
        "frames": export_animation(
            {"frames": frames, "fps": FPS, "target_rest": rest_pose(), "name": source}
        )["frames"],
    }


def gait_profile(source, strides):
    """Resample measured ankle advance and clearance between successive planted positions."""
    points = np.asarray(json.loads((ROOT / f"data/samples/{source}.json").read_text())["points"])
    progress, clearance = [], []
    for ankle, begin, end in strides:
        p = points[begin : end + 1, ankle]
        travel = p[-1] - p[0]
        travel[1] = 0
        length = np.linalg.norm(travel)
        phase = np.linspace(0, 1, len(p))
        grid = np.linspace(0, 1, 25)
        advance = np.maximum.accumulate(((p - p[0]) @ travel / length**2).clip(0, 1))
        height = p[:, 1] - np.interp(phase, (0, 1), p[[0, -1], 1])
        progress.append(np.interp(grid, phase, advance))
        clearance.append(np.interp(grid, phase, np.maximum(height, 0) / length))
    return {
        "source": source,
        "progress": np.mean(progress, axis=0).round(5).tolist(),
        "clearance": np.mean(clearance, axis=0).round(5).tolist(),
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
    # A more extended starting arm than the compact boxing examples. Replay
    # selects the take using the incoming wrist reach and speed.
    p, q = normalized_clip("cmu_lunge_punch")
    for side, peak in enumerate((4.40, 2.53)):
        clips.append(
            bake(
                "Straight", side, p, q, peak - 0.37, peak - 0.07, peak + 0.08,
                peak + 0.34, "CMU 135_09", 0,
            )
        )
    # Avoid noise in diffs while retaining ample precision for local rotations.
    payload = {
        "version": "dollfight-live-actions-1",
        "clips": clips,
        "gaits": [
            gait_profile("cmu_walk", [(13, 29, 52), (17, 49, 72)]),
            gait_profile("cmu_backwalk", [(13, 266, 291), (17, 239, 255)]),
            gait_profile("cmu_strafe", [(13, 10, 26), (17, 28, 42)]),
        ],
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
