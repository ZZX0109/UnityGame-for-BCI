"""Repeat six development trials and draw four time series from actual physics steps."""

import argparse
import csv
from pathlib import Path

import pybullet as p

from experiment import run_one

CASES = ((13, "wrap", "normal"), (13, "wrap", "reduced"), (0, "pinch", "reduced"))
COLORS = {"original": "#C66232", "adaptive": "#007B78"}
INK = "#182F44"


def capture(out):
    out.mkdir(exist_ok=True, parents=True)
    curves = {}
    with (out / "frames.csv").open("w", newline="") as fp:
        writer = None
        for i, case in enumerate(CASES):
            for arm in COLORS:
                data = []
                result = run_one("example", *case, arm, data)
                curves[i, arm] = data
                for step in data:
                    row = {"seed": case[0], "mode": case[1], "condition": case[2], "arm": arm, **step}
                    if writer is None:
                        writer = csv.DictWriter(fp, list(row), lineterminator="\n")
                        writer.writeheader()
                    writer.writerow(row)
                print(case, arm, result["outcome"], result["stop"], result["release_tick"])
    return curves


def plot(out, curves, font):
    import matplotlib

    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib.font_manager import FontProperties

    label = FontProperties(fname=str(font))
    fig, axes = plt.subplots(2, 2, figsize=(12.5, 7.65), dpi=138)
    fig.subplots_adjust(left=0.071, right=0.964, top=0.79, bottom=0.125, wspace=0.19, hspace=0.75)
    fig.patch.set_facecolor("#F6F8FA")
    fig.text(0.044, 0.922, "M11   指垫接触与受控释放", color=INK, fontproperties=label, fontsize=22)
    fig.text(
        0.044,
        0.874,
        "开发集实测轨迹    /    PyBullet 自由刚体    /    240 Hz",
        color="#506575",
        fontproperties=label,
        fontsize=11,
    )
    for x, color, text in ((0.69, COLORS["original"], "原定时控制"), (0.83, COLORS["adaptive"], "闭环调节")):
        fig.add_artist(plt.Line2D([x, x + 0.025], [0.92, 0.92], color=color, lw=3, transform=fig.transFigure))
        fig.text(x + 0.033, 0.92, text, va="center", fontsize=11, color=INK, fontproperties=label)
    panels = (
        (0, "x", 1000, "常规包握    横向位置（mm）", "种子 13    末段开指造成的横向反推减小", 185, (-27, 19)),
        (
            1,
            "z",
            1000,
            "低摩擦包握    抬升高度（mm）",
            "种子 13    同一物体，保持窗内超过 50 mm",
            0,
            (-4, 71),
        ),
        (
            1,
            "load",
            1,
            "低摩擦包握    单侧驱动上限（N）",
            "种子 13    滑移时增力，受支撑后逐步卸载",
            0,
            (-0.3, 10),
        ),
        (
            2,
            "lift",
            1000,
            "低摩擦捏取    升降台指令（mm）",
            "种子 0    失握风险触发中止，计为失败",
            0,
            (-4, 71),
        ),
    )
    for ax, (case, name, scale, title, note, start, yrange) in zip(axes.flat, panels, strict=True):
        ax.set_facecolor("white")
        ax.set_title(title, loc="left", color=INK, pad=11, fontsize=13, fontproperties=label)
        if name == "x":
            ax.axvspan(254, 263, color="#D7E8F5")
        else:
            ax.axvspan(118, 149, color="#D7E8F5")
        if name == "z":
            ax.axhline(50, color="#748195", linestyle="--", lw=1.0)
            ax.text(6, 52, "50", color="#627587", fontsize=9)
        for arm, color in COLORS.items():
            values = [f[name] * scale for f in curves[case, arm]]
            ax.plot(values, color=color, lw=2.2)
        ax.set_xlim(start, 263)
        ax.set_ylim(*yrange)
        ax.set_xticks([185, 200, 218, 230, 245, 254, 263] if start else [0, 64, 118, 150, 204, 263])
        ax.tick_params(axis="both", labelsize=9, colors="#5A6A78", length=0, pad=5)
        ax.grid(axis="y", lw=0.7, color="#D6E1E8")
        ax.spines[:].set_visible(False)
        ax.text(0, -0.29, note, fontsize=10, color=INK, fontproperties=label, transform=ax.transAxes)
    fig.text(
        0.044,
        0.015,
        "横轴为仿真步。浅蓝区域为评分窗，左上取末 10 帧，其余取保持期 32 帧。上限为模拟电机指令，接触反力另计。",
        fontsize=9.5,
        color="#51687A",
        fontproperties=label,
    )
    fig.savefig(out / "traces.png")
    plt.close(fig)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    parser.add_argument("--font", type=Path, help="Draw the optional chart using a Chinese font")
    args = parser.parse_args()
    p.connect(p.DIRECT)
    try:
        source = capture(args.out)
    finally:
        p.disconnect()
    if args.font:
        plot(args.out, source, args.font)
