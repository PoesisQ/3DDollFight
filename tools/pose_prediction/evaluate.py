"""Train a tiny full-body residual MLP on CMU and replay the held-out Astra recordings."""

import argparse
import csv
import hashlib
import json
import os
import subprocess
import tempfile
import time
from pathlib import Path

os.environ.setdefault("OPENBLAS_NUM_THREADS", "1")
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
ROOT_JOINT = 9
HORIZONS = np.array([2, 3])
LIMBS = ((16, 4), (17, 7), (11, 12), (14, 15))
CMU_INDEX = (4, 2, 5, 6, 7, 8, 9, 10, 1, 0, 11, 12, 13, 15, 16, 17, 7, 10, 3)
INPUT, HIDDEN, OUTPUT = 8 * (19 * 4 + 1), 16, 2 * 19 * 3


def features(points, stamps):
    """Astra order in metres. Missing joints are NaN. Return a causal window and its anchor."""
    relative = points - points[:, ROOT_JOINT : ROOT_JOINT + 1]
    visible = np.isfinite(relative).all(axis=2)
    last = np.zeros((19, 3), dtype=np.float32)
    carried = np.empty_like(relative)
    for i in range(8):
        last[visible[i]] = relative[i, visible[i]]
        carried[i] = last
    carried[:-1] -= last
    age = (stamps - stamps[-1])[:, None]
    inputs = np.column_stack((carried.reshape(8, 57), visible, age))
    return inputs.ravel().astype(np.float32), last


def sdk_order(points):
    """Map canonical19 to SDK coordinates. The two hand centres are synthetic."""
    p = np.asarray(points, dtype=np.float32)[:, CMU_INDEX] * [-1, 1, -1]
    for hand, wrist, elbow in ((4, 16, 3), (7, 17, 6)):
        arm = p[:, wrist] - p[:, elbow]
        p[:, hand] += 0.07 * arm / np.maximum(1e-6, np.linalg.norm(arm, axis=1, keepdims=True))
    return p


def cmu_windows():
    splits = {key: ([], []) for key in ("train", "validation")}
    clips = {key: [] for key in splits}
    rng = np.random.default_rng(313)
    for path in sorted((ROOT / "data/samples").glob("cmu_*.json")):
        clip = json.loads(path.read_text(encoding="utf-8-sig"))
        subject = next(Path(k).stem for k in clip["source_hashes"] if k.endswith(".asf"))
        split = "validation" if subject in ("76", "88") else "train"
        clips[split].append(path.stem)
        fps = clip["fps"]
        p = sdk_order(clip["points"])
        for anchor in range(14, len(p) - 3, 2):
            stride = int(rng.integers(1, 3))
            indices = anchor + stride * np.arange(-7, 1)
            history = p[indices].copy()
            limb = LIMBS[rng.integers(4)]
            history[-rng.integers(1, 3) :, limb, :] = np.nan
            # Other occluded joints in the history must not become observations.
            drop = rng.random((8, 19)) < 0.04
            drop[:, ROOT_JOINT] = False
            history[drop] = np.nan
            x, last = features(history, indices / fps)
            target = p[anchor + HORIZONS] - p[anchor + HORIZONS, ROOT_JOINT, None, :]
            splits[split][0].append(x)
            splits[split][1].append((target - last).ravel())
    return {s: tuple(np.asarray(a, np.float32) for a in pair) for s, pair in splits.items()}, clips


def forward(x, weights):
    w, b, v, c = weights
    h = np.tanh(x @ w + b)
    return h, h @ v + c


def train(splits):
    rng = np.random.default_rng(2026)
    x, y = splits["train"]
    vx, vy = splits["validation"]
    weights = [
        rng.normal(0, 0.045, (INPUT, HIDDEN)).astype("f"),
        np.zeros(HIDDEN, "f"),
        rng.normal(0, 0.002, (HIDDEN, OUTPUT)).astype("f"),
        np.zeros(OUTPUT, "f"),
    ]
    first, second = ([np.zeros_like(w) for w in weights] for _ in range(2))
    step, best_loss, best, best_epoch = 0, np.inf, None, 0
    for epoch in range(1, 61):
        for ix in np.array_split(rng.permutation(len(x)), (len(x) + 95) // 96):
            batch = x[ix]
            hidden, out = forward(batch, weights)
            delta = np.clip(out - y[ix], -0.10, 0.10) / len(ix)
            dh = (delta @ weights[2].T) * (1 - hidden**2)
            grads = (batch.T @ dh, dh.sum(0), hidden.T @ delta, delta.sum(0))
            step += 1
            for w, m, v, g in zip(weights, first, second, grads, strict=True):
                m *= 0.9
                m += 0.1 * g
                v *= 0.999
                v += 0.001 * g**2
                w -= 0.001 * (m / (1 - 0.9**step)) / (np.sqrt(v / (1 - 0.999**step)) + 1e-8)
        loss = np.linalg.norm((forward(vx, weights)[1] - vy).reshape(-1, 3), axis=1).mean()
        if loss < best_loss:
            best_loss, best_epoch = loss, epoch
            best = [w.copy() for w in weights]
    return best, best_epoch


def astra_windows():
    for path in sorted((ROOT / "tools/hand_tracking").glob("P[12]-joints.csv")):
        people = {}
        with path.open(encoding="utf-8-sig", newline="") as stream:
            for r in csv.DictReader(stream):
                series = people.setdefault(r["id"], {})
                stamp = float(r["t"])
                if stamp not in series:
                    series[stamp] = np.full((19, 3), np.nan)
                xyz = np.array([float(r[k]) for k in "xyz"]) / 1000
                if int(r["status"]) == 2 and np.isfinite(xyz).all() and 0.2 < xyz[2] < 8:
                    series[stamp][int(r["type"])] = xyz
        for series in people.values():
            ts = np.array(sorted(series))
            p = np.array([series[t] for t in ts])
            for anchor in range(7, len(ts), 4):
                ix = np.arange(anchor - 7, anchor + 1)
                target_time = ts[anchor] + HORIZONS / 30
                hi = np.searchsorted(ts, target_time)
                if hi[-1] >= len(ts) or np.diff(ts[ix[0] : hi[-1] + 1]).max() > 0.105:
                    continue
                if not np.isfinite(p[ix, ROOT_JOINT]).all():
                    continue
                mix = ((target_time - ts[hi - 1]) / (ts[hi] - ts[hi - 1]))[:, None, None]
                truth = (1 - mix) * p[hi - 1] + mix * p[hi]
                truth -= truth[:, ROOT_JOINT : ROOT_JOINT + 1].copy()
                for limb in LIMBS:
                    n = 1 + ((anchor // 4) % 2)
                    if not np.isfinite(p[anchor - n : anchor + 1, limb]).all():
                        continue
                    history = p[ix].copy()
                    history[-n:, limb, :] = np.nan
                    yield path.stem[:2], history, ts[ix], truth, limb


def kalman(windows, scratch):
    input_csv, output_csv = scratch / "windows.csv", scratch / "kalman.csv"
    with input_csv.open("w", newline="") as stream:
        writer = csv.writer(stream)
        for i, (_, history, ts, _, _) in enumerate(windows):
            for row, stamp in zip(history, ts, strict=True):
                fields = [i, stamp]
                for xyz in row:
                    if np.isfinite(xyz).all():
                        fields.extend((2, *(xyz * 1000)))
                    else:
                        fields.extend((0, 0, 0, 0))
                writer.writerow(fields)
    runner = Path(__file__).with_name("ScoreKalman.ps1")
    subprocess.run(
        [
            "powershell",
            "-NoProfile",
            "-ExecutionPolicy",
            "Bypass",
            "-File",
            str(runner),
            "-InputCsv",
            str(input_csv),
            "-OutputCsv",
            str(output_csv),
        ],
        check=True,
    )
    rows = np.loadtxt(output_csv, delimiter=",").reshape(len(windows), 2, 59)
    if not (
        np.all(rows[:, :, 0] == np.arange(len(windows))[:, None])
        and np.all(rows[:, :, 1] == HORIZONS)
    ):
        raise ValueError("Unexpected window order in Kalman output")
    p = rows[:, :, 2:].reshape(-1, 2, 19, 3) / 1000
    return p - p[:, :, ROOT_JOINT : ROOT_JOINT + 1]


def predictions(windows, weights, filtered):
    features_and_anchors = [features(w[1], w[2]) for w in windows]
    x, last = map(np.asarray, zip(*features_and_anchors, strict=True))
    hold = np.broadcast_to(last[:, None], filtered.shape)
    learned = hold + forward(x, weights)[1].reshape(filtered.shape)
    learned -= learned[:, :, ROOT_JOINT : ROOT_JOINT + 1].copy()
    return {"hold": hold, "kalman": filtered, "mlp": learned}


def mpjpe(errors, use):
    return round(float(1000 * errors[use].mean()), 2) if use.any() else None


def named_occlusion():
    from dollfight.pipeline import load_clip, make_run

    config = {"source": "occlusion", "seed": 42, "noise_mm": 5, "dropout": 0}
    run = make_run(config)
    truth = sdk_order(load_clip("occlusion")["points"])
    raw = np.array(
        [
            [xyz if xyz is not None else [np.nan] * 3 for xyz in frame["raw"]]
            for frame in run["frames"]
        ]
    )
    observed = sdk_order(raw)
    observed[:, :, 2] += 2.5  # Place the synthetic actor in SDK camera space.
    visible = np.isfinite(observed).all(-1)
    stamps = np.arange(len(truth)) / run["fps"]
    last_seen = np.maximum.accumulate(np.where(visible, np.arange(len(truth))[:, None], -1), axis=0)
    # Canonical19 has no measured hand-centre targets. The pelvis defines the origin.
    physical = np.ones(19, dtype=bool)
    physical[[4, 7, ROOT_JOINT]] = False
    windows, masked, expired = [], [], []
    for anchor in range(7, len(truth) - max(HORIZONS)):
        missing = ~visible[anchor] & physical
        if not missing.any():
            continue
        future = anchor + HORIZONS
        target = truth[future] - truth[future, ROOT_JOINT : ROOT_JOINT + 1]
        history = slice(anchor - 7, anchor + 1)
        windows.append(
            ("occlusion", observed[history], stamps[history], target, np.where(missing)[0])
        )
        hidden = missing & ~visible[future]
        age = (future[:, None] - last_seen[anchor]) / run["fps"]
        masked.append(hidden)
        expired.append(hidden & (age > 0.18))
    masks = {
        "body_during_occlusion": np.broadcast_to(physical, (len(windows), 2, 19)),
        "masked_at_anchor_and_target": np.array(masked),
        "masked_beyond_180ms": np.array(expired),
    }
    return windows, masks, {"config": config, "fps": run["fps"], "windows": len(windows)}


def occlusion_metrics(windows, masks, estimates):
    target = np.array([w[3] for w in windows])
    truth = np.isfinite(target).all(-1)
    available = {name: np.isfinite(out).all(-1) for name, out in estimates.items()}
    prior = np.array([np.isfinite(w[1]).all(-1).any(0) for w in windows])
    available["hold"] &= prior[:, None]  # Zero is a feature fill, not a held measurement.
    errors = {name: np.linalg.norm(out - target, axis=-1) for name, out in estimates.items()}
    common = np.logical_and.reduce(list(available.values()))
    report = {}
    for name, mask in masks.items():
        report[name] = {}
        for j, horizon in enumerate(HORIZONS):
            eligible = truth[:, j] & mask[:, j]
            use = eligible & common[:, j]
            methods = {}
            for method in estimates:
                own = eligible & available[method][:, j]
                methods[method] = {
                    "predicted": int(own.sum()),
                    "abstained": int(eligible.sum() - own.sum()),
                    "available_mpjpe_mm": mpjpe(errors[method][:, j], own),
                }
            report[name][int(horizon)] = {
                "eligible": int(eligible.sum()),
                "scored": int(use.sum()),
                "mpjpe_mm": {m: mpjpe(err[:, j], use) for m, err in errors.items()},
                "per_method": methods,
            }
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "outputs/pose-prediction")
    args = parser.parse_args()
    splits, clips = cmu_windows()
    weights, epoch = train(splits)
    windows = list(astra_windows())
    if not windows:
        raise ValueError("No paired Astra test windows")
    synthetic, masks, synthetic_report = named_occlusion()
    with tempfile.TemporaryDirectory() as tmp:
        all_filtered = kalman(windows + synthetic, Path(tmp))
    filtered = all_filtered[: len(windows)]
    estimates = predictions(windows, weights, filtered)
    synthetic_report["results"] = occlusion_metrics(
        synthetic, masks, predictions(synthetic, weights, all_filtered[len(windows) :])
    )
    target = np.array([w[3] for w in windows])
    valid = np.isfinite(target).all(-1)
    valid[:, :, ROOT_JOINT] = False
    # A held pose requires a prior reliable point. Compare on identical targets and
    # report the Kalman coverage so abstaining cannot silently improve its score.
    prior = np.array([np.isfinite(w[1]).all(-1).any(0) for w in windows])
    valid &= prior[:, None]
    common = valid & np.isfinite(filtered).all(-1)
    hidden = np.zeros((len(windows), 1, 19), bool)
    fast = np.zeros_like(hidden)
    for i, (_, history, ts, _, limb) in enumerate(windows):
        hidden[i, 0, list(limb)] = True
        for joint in limb:
            seen = np.flatnonzero(np.isfinite(history[:, joint]).all(-1))
            if len(seen) < 2:
                continue
            a, b = seen[-2:]
            relative = history[:, joint] - history[:, ROOT_JOINT]
            speed = np.linalg.norm(relative[b] - relative[a]) / (ts[b] - ts[a])
            fast[i, 0, joint] = speed >= 1.35
    report = {}
    for name, mask in (
        ("body", np.ones_like(hidden)),
        ("masked_limb", hidden),
        ("fast_masked_joint", fast),
    ):
        report[name] = {}
        for j, horizon in enumerate(HORIZONS):
            use = common[:, j] & mask[:, 0]
            report[name][int(horizon)] = {
                "scored": int(use.sum()),
                "eligible": int((valid[:, j] & mask[:, 0]).sum()),
                "mpjpe_mm": {
                    method: mpjpe(np.linalg.norm(out[:, j] - target[:, j], axis=-1), use)
                    for method, out in estimates.items()
                },
            }
    args.output.mkdir(parents=True, exist_ok=True)
    with (args.output / "pose-mlp.bin").open("wb") as stream:
        for w in weights:
            stream.write(w.astype("<f4").tobytes())
    first = features(windows[0][1], windows[0][2])[0]
    forward(first, weights)
    started = time.perf_counter()
    for _ in range(1000):
        forward(first, weights)
    stats = dict(
        clips=clips,
        windows={k: len(v[0]) for k, v in splits.items()},
        test_windows={s: sum(w[0] == s for w in windows) for s in ("P1", "P2")},
        selected_epoch=epoch,
        parameters=sum(w.size for w in weights),
        numpy_forward_ms=(time.perf_counter() - started) * 1000 / 1000,
        test_sha256={
            path.name: hashlib.sha256(path.read_bytes()).hexdigest()
            for path in sorted((ROOT / "tools/hand_tracking").glob("P[12]-joints.csv"))
        },
        results=report,
        named_occlusion=synthetic_report,
    )
    data = json.dumps(stats, ensure_ascii=False, indent=2)
    (args.output / "results.json").write_text(data + "\n", encoding="utf-8")
    print(data)


if __name__ == "__main__":
    main()
