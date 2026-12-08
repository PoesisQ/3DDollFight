"""Compare the exported C# residual MLP with the training code on recorded Astra windows."""

import argparse
import csv
import subprocess
import tempfile
from pathlib import Path

import numpy as np
from evaluate import HIDDEN, INPUT, OUTPUT, ROOT, ROOT_JOINT, astra_windows, features, forward


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, default=ROOT / "outputs/pose-prediction/pose-mlp.bin")
    args = parser.parse_args()
    data = np.fromfile(args.model, dtype="<f4")
    w, b, v, c = np.split(data, np.cumsum([INPUT * HIDDEN, HIDDEN, HIDDEN * OUTPUT]))
    weights = (w.reshape(INPUT, HIDDEN), b, v.reshape(HIDDEN, OUTPUT), c.reshape(OUTPUT))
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
                x, anchor = features(history, times)
                y = anchor + forward(x, weights)[1].reshape(2, 19, 3)
                expected.append((y - y[:, ROOT_JOINT : ROOT_JOINT + 1]) * 1000)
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
    np.testing.assert_allclose(actual, expected, rtol=0, atol=0.002)
    error_mm = np.abs(actual - expected).max()
    print(f"{len(windows)} windows; maximum C#/NumPy coordinate difference: {error_mm:.6f} mm")


if __name__ == "__main__":
    main()
