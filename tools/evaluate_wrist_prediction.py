"""Train a causal wrist-gap predictor on CMU and score it on held-out Astra traces.

Run in a PyTorch environment with numpy, matplotlib and the project's src on PYTHONPATH.
"""

from __future__ import annotations

import argparse
import copy
import csv
import hashlib
import json
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import torch
from torch import nn
from torch.nn import functional as F

from dollfight.kinematics import EDGES, rest_pose
from dollfight.solver import PREDICTION_S, SkeletonSolver

ROOT = Path(__file__).resolve().parents[1]
TIMES = np.arange(-10, 4) / 20  # 0.5 s observed, then 50, 100, 150 ms hidden
ANCHOR = 10
HORIZONS = (100, 150)
CMU_VALIDATION = {"76", "88"}
SEEDS = (7, 19, 43)
STAGE_TO_CAMERA = np.array([-1.0, 1.0, -1.0])
ASTRA_JOINTS = (9, 8, 1, 18, 0, 2, 3, 16, 5, 6, 17, 10, 11, 12, -1, 13, 14, 15, -1)
FEATURES = (
    "upper_arm_xyz",
    "last_observed_forearm_xyz",
    "shoulder_translation_xyz",
    "upper_arm_velocity_xyz",
    "observed_forearm_velocity_xyz",
    "wrist_age",
    "pose_age",
)
METHODS = ("hold", "velocity", "follow_elbow", "project_solver", "tcn")


@dataclass
class Clip:
    name: str
    times: np.ndarray
    points: np.ndarray  # canonical19, camera axes, metres
    valid: np.ndarray


@dataclass
class Example:
    clip: str
    side: str
    start: float
    features: np.ndarray
    length: float
    truth: np.ndarray  # three horizon endpoints; XYZ relative to shoulder
    elbow_base: np.ndarray
    last_wrist: np.ndarray
    history_z: np.ndarray
    reversal: np.ndarray
    solver: np.ndarray | None = None


def cmu_clip(path):
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    points = np.asarray(data["points"]) * STAGE_TO_CAMERA
    subject = next(Path(p).stem for p in data["source_hashes"] if p.endswith(".asf"))
    return subject, Clip(
        path.stem, np.arange(len(points)) / data["fps"], points, np.isfinite(points).all(axis=2)
    )


def astra_clips(path):
    people = {}
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            poses = people.setdefault(row["id"], {})
            pose = poses.setdefault(float(row["t"]), {})
            if int(row["status"]) == 2:
                xyz = np.array([float(row[k]) for k in "xyz"]) / 1000
                if np.isfinite(xyz).all() and 0.2 < xyz[2] < 8:
                    pose[int(row["type"])] = xyz
    for player, poses in people.items():
        times = np.array(sorted(poses))
        points = np.full((len(times), 19, 3), np.nan)
        for i, stamp in enumerate(times):
            for bone, joint in enumerate(ASTRA_JOINTS):
                if joint in poses[stamp]:
                    points[i, bone] = poses[stamp][joint]
        yield Clip(f"{path.name.split('-')[0]}/{player}", times, points, np.isfinite(points).all(2))


def wrist_inputs(clip, ticks, first):
    """ticks are the last available sensor frames; wrist access stops at the gap boundary."""
    shoulder, elbow, wrist = first, first + 1, first + 2
    wrist_ticks = np.minimum(ticks, ticks[ANCHOR])
    upper = clip.points[ticks, elbow] - clip.points[ticks, shoulder]
    forearm = clip.points[wrist_ticks, wrist] - clip.points[wrist_ticks, elbow]
    translation = clip.points[ticks, shoulder] - clip.points[ticks[0], shoulder]
    past_length = np.linalg.norm(upper[: ANCHOR + 1], axis=1) + np.linalg.norm(
        forearm[: ANCHOR + 1], axis=1
    )
    length = float(np.clip(np.median(past_length), 0.25, 1.05))
    # Share the model between sides. Only X changes sign, so Z still increases away from camera.
    sign = np.array([1 if first == 5 else -1, 1, 1])
    vectors = [
        upper,
        forearm,
        translation,
        np.diff(upper, axis=0, prepend=upper[:1]) * 20,
        np.diff(forearm, axis=0, prepend=forearm[:1]) * 20,
    ]
    query = clip.times[ticks[ANCHOR]] + TIMES
    ages = np.column_stack((query - clip.times[wrist_ticks], query - clip.times[ticks]))
    features = np.column_stack([v * sign / length for v in vectors] + [np.maximum(ages, 0) * 8])
    return (
        features.astype("float32"),
        length,
        (upper + forearm)[ANCHOR + 1 :] * sign,
        (upper[ANCHOR] + forearm[ANCHOR]) * sign,
        (upper + forearm)[: ANCHOR + 1, 2],
    )


def interpolated_target(clip, query, first):
    # Scoring labels only. The model never receives these interpolated samples.
    hi = np.clip(np.searchsorted(clip.times, query), 1, len(clip.times) - 1)
    lo = hi - 1
    blend = ((query - clip.times[lo]) / (clip.times[hi] - clip.times[lo]))[:, None]
    a = clip.points[lo, first + 2] - clip.points[lo, first]
    b = clip.points[hi, first + 2] - clip.points[hi, first]
    return a + blend * (b - a)


def solver_baseline(clip, ticks, first, sample_times=TIMES):
    points = clip.points[ticks].copy()
    valid = clip.valid[ticks].copy()
    # Estimate rest lengths in the same observed half second available to the network.
    template = rest_pose() * STAGE_TO_CAMERA
    rest = template.copy()
    for parent, child in EDGES:
        seen = (valid[:, parent] & valid[:, child])[: ANCHOR + 1]
        delta = template[child] - template[parent]
        if np.any(seen):
            measured = (points[: ANCHOR + 1, child] - points[: ANCHOR + 1, parent])[seen]
            distance = np.median(np.linalg.norm(measured, axis=1))
            if 0.015 < distance < 1.2:
                delta = delta * distance / np.linalg.norm(delta)
        rest[child] = rest[parent] + delta
    valid[ANCHOR + 1 :, first + 2] = False
    points[~valid] = np.nan
    solver = SkeletonSolver(rest)
    predictions = []
    for stamp, pose, seen in zip(sample_times, points, valid, strict=True):
        solved, _, _ = solver.process(pose, seen.astype(float), stamp)
        if stamp > 0:
            predictions.append(solved[first + 2] - solved[first])
    return np.array(predictions) * [1 if first == 5 else -1, 1, 1]


def make_examples(clip, *, observation_stride=1, spacing=0.15, with_solver=False):
    times = clip.times
    available = np.arange(0, len(times), observation_stride)
    examples = []
    for first, side in ((5, "L"), (8, "R")):
        next_start = -np.inf
        for anchor in available:
            stamp = times[anchor]
            if stamp < next_start - 1e-8 or stamp + TIMES[0] < times[0] - 1e-8:
                continue
            if stamp + TIMES[-1] > times[-1] + 1e-8:
                break
            ticks = available[np.searchsorted(times[available], stamp + TIMES + 1e-9, "right") - 1]
            end = min(np.searchsorted(times, stamp + TIMES[-1]), len(times) - 1)
            section = slice(ticks[0], end + 1)
            if not clip.valid[section, first : first + 3].all():
                continue
            if np.any(np.diff(times[section]) > 0.105):
                continue
            x, length, base, last, history = wrist_inputs(clip, ticks, first)
            targets = interpolated_target(clip, stamp + TIMES[ANCHOR + 1 :], first)
            targets[:, 0] *= 1 if first == 5 else -1
            previous_z = interpolated_target(clip, np.array([stamp - 0.1]), first)[0, 2]
            # Moving towards the camera beforehand and back away during the gap (5 mm margin).
            reverse = (last[2] - previous_z < -0.005) & (targets[:, 2] - last[2] > 0.005)
            baseline = solver_baseline(clip, ticks, first) if with_solver else None
            examples.append(
                Example(
                    clip.name,
                    side,
                    stamp,
                    x,
                    length,
                    targets,
                    base,
                    last,
                    history,
                    reverse,
                    baseline,
                )
            )
            next_start = stamp + spacing
    return examples


class CausalBlock(nn.Module):
    def __init__(self, width, dilation):
        super().__init__()
        self.padding = 2 * dilation
        self.conv = nn.Conv1d(width, width, 3, dilation=dilation)

    def forward(self, x):
        return x + F.silu(self.conv(F.pad(x, (self.padding, 0))))


class WristTCN(nn.Module):
    """Predict change of forearm relative to its last observation, in arm lengths."""

    def __init__(self, width=24):
        super().__init__()
        self.body = nn.Sequential(
            nn.Conv1d(17, width, 1),
            *(CausalBlock(width, d) for d in (1, 2, 4)),
            nn.Conv1d(width, 3, 1),
        )
        nn.init.zeros_(self.body[-1].weight)
        nn.init.zeros_(self.body[-1].bias)

    def forward(self, x):
        velocity = self.body(x.transpose(1, 2)).transpose(1, 2)
        return velocity * x[:, :, 15:16] / 8  # seconds since last observed wrist


def tensors(examples):
    x = np.stack([e.features for e in examples])
    delta = np.stack([(e.truth - e.elbow_base) / e.length for e in examples])
    lengths = np.array([e.length for e in examples])
    return tuple(torch.from_numpy(a.astype("float32")) for a in (x, delta, lengths))


def fit(training, validation, seed, epochs):
    torch.manual_seed(seed)
    x, y, _ = training
    vx, vy, lengths = validation
    net = WristTCN()
    opt = torch.optim.AdamW(net.parameters(), lr=0.0015, weight_decay=0.001)
    best_score, best_epoch, best = float("inf"), 0, None
    for epoch in range(1, epochs + 1):
        net.train()
        for batch in torch.randperm(len(x)).split(192):
            estimate = net(x[batch])[:, ANCHOR + 1 :]
            loss = F.smooth_l1_loss(estimate, y[batch], beta=0.025)
            opt.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(net.parameters(), 1.0)
            opt.step()
        net.eval()
        with torch.inference_mode():
            residual = net(vx)[:, -2:, 2] - vy[:, -2:, 2]
            score = (residual.abs() * lengths[:, None]).mean().item() * 1000
        if score < best_score:
            best_score, best_epoch, best = score, epoch, copy.deepcopy(net.state_dict())
        if epoch - best_epoch >= 7:
            break
    net.load_state_dict(best)
    return net.eval(), {"seed": seed, "epoch": best_epoch, "validation_z_mae_mm": best_score}


@torch.inference_mode()
def predict(net, examples):
    x = torch.from_numpy(np.stack([e.features for e in examples]))
    lengths = np.asarray([e.length for e in examples], dtype=np.float32)
    residual = net(x)[:, ANCHOR + 1 :].numpy() * lengths[:, None, None]
    return np.stack([e.elbow_base for e in examples]) + residual


def verify_causality(net, clip, example):
    anchor = np.searchsorted(clip.times, example.start)
    ticks = np.searchsorted(clip.times, example.start + TIMES + 1e-9, "right") - 1
    first = 5 if example.side == "L" else 8
    modified = Clip(clip.name, clip.times, clip.points.copy(), clip.valid.copy())
    modified.points[anchor + 1 :, first + 2] += 100
    x, _, base, _, _ = wrist_inputs(modified, ticks, first)
    np.testing.assert_array_equal(x, example.features)
    np.testing.assert_array_equal(base, example.elbow_base)
    np.testing.assert_array_equal(solver_baseline(modified, ticks, first), example.solver)
    with torch.inference_mode():
        original = torch.from_numpy(x.copy())[None]
        changed = original.clone()
        changed[:, -1] += 50
        torch.testing.assert_close(net(original)[:, :-1], net(changed)[:, :-1], rtol=0, atol=0)


def metrics(examples, predictions, indices, step):
    if not len(indices):
        return {"n": 0}
    truth = np.stack([examples[i].truth[step] for i in indices])
    report = {"n": len(indices)}
    for name, values in predictions.items():
        delta = (values[indices, step] - truth) * 1000
        z = np.abs(delta[:, 2])
        report[name] = {
            "z_mae_mm": float(z.mean()),
            "z_p95_mm": float(np.percentile(z, 95)),
            "xyz_mean_mm": float(np.linalg.norm(delta, axis=1).mean()),
        }
    return report


def velocity_prediction(example):
    # Estimate wrist/shoulder relative velocity over the preceding 100 ms.
    # At low recording rates the actual earlier observation predates that tick.
    earlier = example.features[ANCHOR - 2]
    previous = (earlier[:3] + earlier[3:6]) * example.length
    velocity = (example.last_wrist - previous) / (0.1 + earlier[-1] / 8)
    velocity *= min(1.0, 2.0 / max(np.linalg.norm(velocity), 1e-8))
    return example.last_wrist + TIMES[ANCHOR + 1 :, None] * velocity


def compare(test, tcn):
    predictions = {
        "hold": np.repeat(np.stack([e.last_wrist for e in test])[:, None], 3, axis=1),
        "velocity": np.stack([velocity_prediction(e) for e in test]),
        "follow_elbow": np.stack([e.elbow_base for e in test]),
        "project_solver": np.stack([e.solver for e in test]),
        "tcn": tcn,
    }
    groups = {}
    for h, step in zip(HORIZONS, (1, 2), strict=True):
        subset = {
            "all": list(range(len(test))),
            "P1": [],
            "P2": [],
            "reach_then_retract": [],
            "z_motion_at_least_10mm": [],
        }
        for i, e in enumerate(test):
            subset[e.clip.split("/")[0]].append(i)
            if e.reversal[step]:
                subset["reach_then_retract"].append(i)
            if abs(e.truth[step, 2] - e.last_wrist[2]) >= 0.010:
                subset["z_motion_at_least_10mm"].append(i)
        groups[str(h)] = {k: metrics(test, predictions, v, step) for k, v in subset.items()}
    return predictions, groups


def solver_before_cutoff(clips, examples):
    """Replay the same gaps one millisecond before the historical 150 ms expiry."""
    source = {clip.name: clip for clip in clips}
    sample_times = TIMES.copy()
    sample_times[-1] = 0.149
    errors = []
    for e in examples:
        clip = source[e.clip]
        ticks = np.searchsorted(clip.times, e.start + sample_times + 1e-9, "right") - 1
        first = 5 if e.side == "L" else 8
        prediction = solver_baseline(clip, ticks, first, sample_times)[-1, 2]
        reference = interpolated_target(clip, np.array([e.start + sample_times[-1]]), first)[0, 2]
        errors.append(abs(prediction - reference) * 1000)
    return {"horizon_ms": 149, "n": len(errors), "z_mae_mm": float(np.mean(errors))}


def run_solver_replay(output):
    paths = sorted((ROOT / "tools/hand_tracking").glob("P[12]-joints.csv"))
    clips = [clip for path in paths for clip in astra_clips(path)]
    examples = [sample for clip in clips for sample in make_examples(clip, with_solver=True)]
    if not examples:
        raise ValueError("No continuously tracked Astra arm windows")
    predictions = {
        "hold": np.repeat(np.stack([e.last_wrist for e in examples])[:, None], 3, axis=1),
        "follow_elbow": np.stack([e.elbow_base for e in examples]),
        "project_solver": np.stack([e.solver for e in examples]),
    }
    report = {
        "label": "SDK status 2 reference, artificially masked wrist, shoulder-relative metres.",
        "astra_sha256": {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in paths},
        "prediction_horizon_ms": round(PREDICTION_S * 1000),
        "metrics": {
            str(h): metrics(examples, predictions, list(range(len(examples))), step)
            for h, step in ((100, 1), (150, 2))
        },
        "solver_at_149ms": solver_before_cutoff(clips, examples),
    }
    output.mkdir(parents=True, exist_ok=True)
    result = json.dumps(report, indent=2)
    (output / "solver-replay.json").write_text(result + "\n", encoding="utf-8")
    print(result)


def plot_example(examples, predictions):
    # Illustrate the first scored reversal; selection uses only reference motion.
    i = next((k for k, e in enumerate(examples) if e.reversal[-1]), 0)
    e = examples[i]
    return {
        "clip": e.clip,
        "side": e.side,
        "gap_start_s": e.start,
        "history_ms": (TIMES[: ANCHOR + 1] * 1000).tolist(),
        "observed_mm": (e.history_z * 1000).tolist(),
        "target_ms": [0, 50, 100, 150],
        "reference_mm": (1000 * np.r_[e.last_wrist[2], e.truth[:, 2]]).tolist(),
        "prediction_mm": {
            m: (1000 * np.r_[e.last_wrist[2], predictions[m][i, :, 2]]).tolist() for m in METHODS
        },
    }


def run(output, epochs):
    torch.set_num_threads(3)
    train, val, split = [], [], {"train": [], "validation": []}
    for path in sorted((ROOT / "data/samples").glob("cmu_*.json")):
        subject, clip = cmu_clip(path)
        validating = subject in CMU_VALIDATION
        split["validation" if validating else "train"].append(path.stem)
        for stride in (1, 2):  # histories at 30 and 15 Hz; labels retain the native clip rate
            examples = make_examples(
                clip, observation_stride=stride, spacing=0.15 if validating else 0.065
            )
            (val if validating else train).extend(examples)
    print(f"CMU train={len(train)} validation={len(val)}", flush=True)
    train_set, val_set = tensors(train), tensors(val)
    models = []
    for seed in SEEDS:
        net, log = fit(train_set, val_set, seed, epochs)
        print(log, flush=True)
        models.append((net, log))
    net, selected = min(models, key=lambda item: item[1]["validation_z_mae_mm"])
    clips, provenance = [], {}
    for path in sorted((ROOT / "tools/hand_tracking").glob("P[12]-joints.csv")):
        clips.extend(astra_clips(path))
        provenance[path.name] = hashlib.sha256(path.read_bytes()).hexdigest()
    test = [e for clip in clips for e in make_examples(clip, with_solver=True)]
    if not test:
        raise ValueError("No continuously tracked Astra arm windows")
    verify_causality(net, next(c for c in clips if c.name == test[0].clip), test[0])
    tcn = predict(net, test)
    preds, groups = compare(test, tcn)
    seed_scores = []
    truth = np.stack([e.truth for e in test])
    for model, log in models:
        z_mae = np.abs(predict(model, test)[:, -2:, 2] - truth[:, -2:, 2]).mean(axis=0) * 1000
        seed_scores.append({**log, "astra_z_mae_mm_100_150": z_mae.tolist()})
    inp = torch.from_numpy(test[0].features)[None]
    elapsed = []
    with torch.inference_mode():
        for i in range(120):
            tick = time.perf_counter_ns()
            net(inp)
            if i >= 20:
                elapsed.append((time.perf_counter_ns() - tick) / 1e6)
    output.mkdir(parents=True, exist_ok=True)
    torch.save(
        {
            "state_dict": net.state_dict(),
            "features": FEATURES,
            "times_s": TIMES.tolist(),
            "anchor": ANCHOR,
            "selection": selected,
        },
        output / "wrist-tcn.pt",
    )
    report = {
        "split": split,
        "validation_subjects": sorted(CMU_VALIDATION),
        "n_cmu_train": len(train),
        "n_cmu_validation": len(val),
        "astra_sha256": provenance,
        "recordings": {
            c.name: {"frames": len(c.times), "duration_s": float(c.times[-1] - c.times[0])}
            for c in clips
        },
        "label": "SDK status 2. Interpolation is for labels only. Inputs use last observation.",
        "task": "Occluded wrist only. Shoulder and elbow remain visible during the gap.",
        "gap_spacing_s_per_arm": 0.15,
        "solver_prediction_horizon_ms": round(PREDICTION_S * 1000),
        "solver_before_cutoff": solver_before_cutoff(clips, test),
        "selected": selected,
        "seeds": seed_scores,
        "hidden_wrist_and_temporal_leak_checks": "passed",
        "groups": groups,
        "example": plot_example(test, preds),
        "parameter_count": sum(p.numel() for p in net.parameters()),
        "cpu_model_only_ms_p50_p95": np.percentile(elapsed, [50, 95]).tolist(),
        "torch": str(torch.__version__),
    }
    (output / "results.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    write_gaps(output, test, preds)
    # Isolate matplotlib's native libraries from the training environment's OpenMP runtime.
    subprocess.run(
        [sys.executable, str(Path(__file__).with_name("plot_wrist_prediction.py")), str(output)],
        check=True,
    )
    for h in HORIZONS:
        print(h, groups[str(h)]["all"], flush=True)


def write_gaps(output, test, preds):
    with (output / "gaps.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream)
        writer.writerow(
            [
                "clip",
                "side",
                "gap_start_s",
                "gap_ms",
                "reach_then_retract",
                "reference_relative_z_mm",
                *(m + "_relative_z_mm" for m in METHODS),
            ]
        )
        for i, e in enumerate(test):
            for h, step in zip(HORIZONS, (1, 2), strict=True):
                writer.writerow(
                    [
                        e.clip,
                        e.side,
                        e.start,
                        h,
                        int(e.reversal[step]),
                        e.truth[step, 2] * 1000,
                        *(preds[m][i, step, 2] * 1000 for m in METHODS),
                    ]
                )


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "outputs/wrist-prediction")
    parser.add_argument("--epochs", type=int, default=40)
    parser.add_argument(
        "--solver-only", action="store_true", help="score the current solver without training"
    )
    args = parser.parse_args()
    if args.epochs < 1:
        parser.error("epochs must be positive")
    if args.solver_only:
        run_solver_replay(args.output)
    else:
        run(args.output, args.epochs)
