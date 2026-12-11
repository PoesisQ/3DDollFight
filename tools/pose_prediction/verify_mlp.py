"""Compare the exported C# DCT-Manifold-siMLPe predictor with NumPy on recorded Astra windows."""

import argparse
import csv
import subprocess
import tempfile
from pathlib import Path

import numpy as np
from evaluate import (
    CTX_DIM,
    HIDDEN,
    MOT_DIM,
    OUT_HORIZONS,
    ROOT,
    ROOT_JOINT,
    astra_windows,
    manifold_predict_single,
)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, default=ROOT / "outputs/pose-prediction/pose-mlp.bin")
    args = parser.parse_args()
    data = np.fromfile(args.model, dtype="<f4")
    w_mot, w_ctx, b_ctx, v_out = np.split(
        data, np.cumsum([MOT_DIM * HIDDEN, CTX_DIM * HIDDEN, HIDDEN])
    )
    weights = (
        w_mot.reshape(MOT_DIM, HIDDEN),
        w_ctx.reshape(CTX_DIM, HIDDEN),
        b_ctx,
        v_out.reshape(HIDDEN, OUT_HORIZONS),
    )
    windows = [(history, ts) for _, history, ts, _, _ in astra_windows()]
    if not windows:
        raise ValueError("No recorded Astra windows")
    # Include carry-forward through an absent pelvis and joints never seen in history.
    masked = windows[0][0].copy()
    masked[:, 16] = np.nan
    masked[[1, 7], ROOT_JOINT] = np.nan
    windows.extend([(masked, windows[0][1]), (np.full_like(masked, np.nan), windows[0][1])])

    expected = []
    with tempfile.TemporaryDirectory() as tmp:
        source, result = Path(tmp) / "input.csv", Path(tmp) / "csharp.csv"
        with source.open("w", newline="") as stream:
            writer = csv.writer(stream)
            for window, (history, times) in enumerate(windows):
                for t, joints in zip(times, history, strict=True):
                    row = [window, t]
                    for xyz in joints:
                        row.extend((2 if np.isfinite(xyz).all() else 0, *(xyz * 1000)))
                    writer.writerow(row)
                pred_m = manifold_predict_single(history, times, weights)
                expected.append((pred_m * np.float32(1000.0)).astype(np.float32))
        subprocess.run(
            [
                "powershell",
                "-NoProfile",
                "-ExecutionPolicy",
                "Bypass",
                "-File",
                str(Path(__file__).with_name("ScoreKalman.ps1")),
                "-InputCsv",
                str(source),
                "-OutputCsv",
                str(result),
                "-Model",
                str(args.model.resolve()),
                "-Benchmark",
            ],
            check=True,
        )
        output = np.loadtxt(result, delimiter=",").reshape(len(windows), 2, 59)
    np.testing.assert_array_equal(
        output[:, :, 0], np.broadcast_to(np.arange(len(windows))[:, None], output.shape[:2])
    )
    np.testing.assert_array_equal(output[:, :, 1], np.broadcast_to([2, 3], output.shape[:2]))
    actual = output[:, :, 2:].reshape(-1, 2, 19, 3)
    expected_arr = np.asarray(expected, dtype=np.float64)
    np.testing.assert_allclose(actual, expected_arr, rtol=0, atol=0.002)
    error_mm = np.abs(actual - expected_arr).max()
    print(f"{len(windows)} windows; maximum C#/NumPy coordinate difference: {error_mm:.6f} mm")


if __name__ == "__main__":
    main()
