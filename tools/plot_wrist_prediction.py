"""Render a saved wrist-gap comparison without loading the training runtime."""

import argparse
import json
from pathlib import Path

import matplotlib
import numpy as np

matplotlib.use("Agg")
import matplotlib.pyplot as plt  # noqa: E402

NAMES = {
    "hold": "保持腕部相对位置",
    "velocity": "按腕部速度外推",
    "follow_elbow": "跟随肘部移动",
    "project_solver": "项目 Python 求解器",
    "tcn": "因果 TCN",
}


def render(folder):
    report = json.loads((folder / "results.json").read_text(encoding="utf-8"))
    plt.rcParams.update(
        {
            "font.family": "sans-serif",
            "font.sans-serif": ["Microsoft YaHei", "Noto Sans CJK SC", "SimHei", "DejaVu Sans"],
            "axes.unicode_minus": False,
            "font.size": 10,
        }
    )
    fig, (summary, trace) = plt.subplots(1, 2, figsize=(11.8, 4.5), layout="constrained")
    ys = np.arange(len(NAMES))
    for h, offset, color in [(100, -0.18, "#22827D"), (150, 0.18, "#37568C")]:
        rows = report["groups"][str(h)]["all"]
        values = [rows[method]["z_mae_mm"] for method in NAMES]
        bars = summary.barh(ys + offset, values, height=0.30, color=color, label=f"{h} ms")
        summary.bar_label(bars, labels=[f"{v:.1f}" for v in values], padding=3, fontsize=9)
    summary.set(
        yticks=ys,
        yticklabels=list(NAMES.values()),
        xlabel="腕部相对深度的平均绝对误差（毫米）",
        title=f"双摄实机回放 · {rows['n']} 个遮挡区间",
    )
    summary.invert_yaxis()
    summary.margins(x=0.15)
    summary.legend(loc="upper right", frameon=False)

    example = report["example"]
    trace.axvspan(0, 150, color="#E8EEF5", zorder=0)
    trace.axvline(0, color="#768493", lw=0.8)
    trace.plot(example["history_ms"], example["observed_mm"], color="#222B33", lw=2)
    trace.plot(
        example["target_ms"],
        example["reference_mm"],
        "o-",
        color="#222B33",
        lw=2,
        ms=4,
        zorder=5,
        label="SDK 参考轨迹",
    )
    for method, color in [("hold", "#888278"), ("follow_elbow", "#22827D"), ("tcn", "#3758A0")]:
        trace.plot(
            example["target_ms"],
            example["prediction_mm"][method],
            ".--",
            color=color,
            label=NAMES[method],
        )
    side = "左腕" if example["side"] == "L" else "右腕"
    trace.set(
        xlabel="距最后可见腕点的时间（毫秒）",
        ylabel="手腕 Z − 同侧肩膀 Z（毫米）",
        title=f"{example['clip'].split('/')[0]} {side} · {example['gap_start_s']:.2f} 秒",
    )
    trace.legend(loc="best", frameon=False, fontsize=8, ncol=2)
    for axis in (summary, trace):
        axis.spines[["top", "right"]].set_visible(False)
    fig.savefig(folder / "comparison.png", dpi=155)
    plt.close(fig)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    render(parser.parse_args().folder)
