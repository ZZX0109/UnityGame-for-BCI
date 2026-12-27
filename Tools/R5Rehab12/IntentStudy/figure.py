"""Recreate the one-page study chart from the checked logs. No external image assets."""

import csv
import gzip
from collections import Counter

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch, Rectangle
from report import DEFAULT

INK = "#112f44"
MUTED = "#4c6576"
TEAL = "#027969"
MINT = "#dff4ef"
LINE = "#d8e3ea"
BLUE = "#38749b"
ORANGE = "#a5431d"
PAPER = "#f2f6f7"
plt.rcParams.update(
    {
        "font.family": ["Noto Sans CJK JP", "DejaVu Sans"],
        "axes.spines.top": False,
        "axes.spines.right": False,
        "axes.spines.left": False,
        "axes.spines.bottom": False,
        "axes.labelcolor": MUTED,
        "xtick.color": MUTED,
        "ytick.color": INK,
        "xtick.major.size": 0,
        "ytick.major.size": 0,
        "font.size": 11,
    }
)


def rows(path):
    with gzip.open(path, "rt", encoding="utf8") as stream:
        for r in csv.DictReader(stream):
            if r["arm"] == "fixed50":
                yield r


def main():
    primary = [r for r in rows(DEFAULT / "trials.csv.gz") if r["cohort"] == "new"]
    alternate = [
        r for r in rows(DEFAULT / "transfer-trials.csv.gz") if r["cohort"] == "variable"
    ]

    def stats(source, model, kind="grip"):
        return [r for r in source if r["kind"] == kind and r["model"] == model]

    def count(source, model, metric):
        return sum(int(r[metric]) for r in stats(source, model))

    fig = plt.figure(figsize=(14.2, 9.35), facecolor=PAPER)

    def write(x, y, text, size=11, color=INK, bold=False, align="left"):
        fig.text(
            x,
            y,
            text,
            fontsize=size,
            color=color,
            fontweight="bold" if bold else "normal",
            ha=align,
            va="center",
        )

    def box(x, y, w, h):
        fig.add_artist(
            FancyBboxPatch(
                (x, y),
                w,
                h,
                boxstyle="round,pad=0.004,rounding_size=0.012",
                transform=fig.transFigure,
                facecolor="white",
                edgecolor=LINE,
                zorder=-2,
            )
        )

    def tag(x, y, label, color):
        fig.add_artist(
            Rectangle(
                (x, y - 0.005),
                0.008,
                0.010,
                transform=fig.transFigure,
                facecolor=color,
                edgecolor="none",
            )
        )
        write(x + 0.013, y, label, 10, MUTED)

    write(0.042, 0.954, "R5.2     /     M12     合成脑电运动想象", 12, TEAL, True)
    write(
        0.958,
        0.954,
        "250 Hz    ·    32 通道    ·    固定 50% 几何辅助",
        11,
        MUTED,
        False,
        "right",
    )
    write(0.042, 0.897, "闭合和张开都在正确时段，才算完成一次抓放", 23, INK, True)
    write(
        0.042,
        0.846,
        "各方案使用相同信号和物体偏移。主组有 1,024 条抓放和 1,024 条配对静息信号。",
        12,
        MUTED,
    )
    box(0.04, 0.488, 0.52, 0.308)
    box(0.58, 0.488, 0.38, 0.308)
    box(0.04, 0.099, 0.52, 0.35)
    box(0.58, 0.099, 0.38, 0.35)
    write(0.058, 0.759, "01    五个方案的严格完成次数", 14, INK, True)
    tag(0.365, 0.758, "严格完成", TEAL)
    tag(0.455, 0.758, "放好但不合格", "#eeb079")
    ax = fig.add_axes([0.174, 0.530, 0.334, 0.189])
    variants = ["r4", "spatial", "network", "linear_filter", "filtered"]
    labels = ["原 R4", "多窗线性", "多窗神经网络", "线性＋时序", "神经网络＋时序"]
    for j, mode in enumerate(variants):
        n = count(primary, mode, "strict")
        placed = count(primary, mode, "placed")
        ax.barh(j, 1024, color="#eaf0f3", height=0.55)
        ax.barh(j, n, color=TEAL, height=0.55)
        ax.barh(j, placed - n, left=n, color="#eeb079", height=0.55)
        ax.text(1040, j, str(n), va="center", color=INK, weight="bold")
    ax.set_xlim(0, 1030)
    ax.set_xticks([])
    ax.set_yticks(range(5), labels)
    ax.invert_yaxis()
    write(0.058, 0.510, "条长上限为 1,024 次，右侧标出严格完成数。", 10, MUTED)
    write(0.598, 0.759, "02    主组的六类终局", 14, INK, True)
    for j, (key, text) in enumerate(
        [
            ("strict", "严格完成"),
            ("placed_wrong", "放好但不合格"),
            ("held_reject", "握持中拒判"),
            ("miss", "闭合未接触"),
            ("no_close", "未闭合"),
            ("unfinished", "接触后未完成"),
        ]
    ):
        y = 0.681 - j * 0.033
        if j == 0:
            fig.add_artist(
                Rectangle(
                    (0.594, y - 0.015),
                    0.352,
                    0.030,
                    transform=fig.transFigure,
                    facecolor=MINT,
                    edgecolor="none",
                    zorder=-1,
                )
            )
        write(0.601, y, text, 11, TEAL if j == 0 else INK, j == 0)
        for x, mode, label in (
            (0.803, "r4", "原 R4"),
            (0.935, "filtered", "神经网络＋时序"),
        ):
            if j == 0:
                write(x, 0.718, label, 10, MUTED, False, "right")
            n = sum(r["outcome"] == key for r in stats(primary, mode))
            write(x, y, str(n), 11, TEAL if j == 0 else INK, j == 0, "right")
    write(0.058, 0.410, "03    握持中拒判发生的时刻", 14, INK, True)
    tag(0.346, 0.410, "原 R4", BLUE)
    tag(0.417, 0.410, "神经网络＋时序", ORANGE)
    ax = fig.add_axes([0.100, 0.188, 0.421, 0.172])
    for a, b, label in [(1, 3, "闭合"), (3, 4, "静息"), (4, 6, "张开")]:
        ax.axvspan(a, b, color=MINT if a != 3 else PAPER, alpha=0.75)
        ax.text(
            (a + b) / 2, 181, label, color=MUTED, va="center", ha="center", fontsize=10
        )
    for mode, color in (("r4", BLUE), ("filtered", ORANGE)):
        counts = Counter(
            int(r["halt_ms"]) / 1000
            for r in stats(primary, mode)
            if r["outcome"] == "held_reject"
        )
        times = [round(1 + i / 5, 1) for i in range(26)]
        ax.plot(times, [counts[t] for t in times], color=color, lw=2, marker="o", ms=3)
        time, n = counts.most_common(1)[0]
        ax.annotate(
            f"{n}",
            (time, n),
            xytext=(10, -9),
            textcoords="offset points",
            color=color,
            weight="bold",
        )
    ax.set_xlim(1, 6)
    ax.set_ylim(0, 200)
    ax.set_yticks([0, 50, 100, 150])
    ax.set_ylabel("次数")
    ax.set_xlabel("源时钟  /  秒")
    write(0.058, 0.121, "以首次拒判导致安全停止的时刻计数，握持期拒判即停。", 10, MUTED)
    write(0.598, 0.410, "04    改变频率与相位后", 14, INK, True)
    write(0.598, 0.371, "独立生成器，每组 256 条抓放与 256 条静息。", 10, MUTED)
    for j, (model, label) in enumerate(
        [("filtered", "固定频率"), ("tuned_bands", "首秒估频")]
    ):
        x = 0.599 + j * 0.177
        write(x, 0.322, label, 12, INK, True)
        n = count(alternate, model, "strict")
        write(x, 0.267, f"{n} / 256", 20, TEAL, True)
        write(x, 0.228, "严格完成", 10, MUTED)
        k = sum(bool(r["actions_ms"]) for r in stats(alternate, model, "idle"))
        write(x, 0.177, f"静息误闭合   {k} 次", 11, ORANGE if k else INK)
    write(0.598, 0.121, "估频组未观察到误闭合，仍需独立实采验证。", 10, MUTED)
    write(
        0.042,
        0.051,
        "仅限离线仿真    /    无人体脑电、Unity 物理、PICO 或设备实测。不同信号组分别统计。",
        11,
        TEAL,
        True,
    )
    fig.savefig(DEFAULT / "results.png", dpi=150)
    plt.close(fig)


if __name__ == "__main__":
    main()
