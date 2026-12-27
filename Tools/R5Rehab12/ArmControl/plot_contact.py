"""Contrast measured pad orientation, bilateral loads and yaw through a stop."""
import argparse
import csv
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

COLORS = {"baseline":"#c54d33", "timing_only":"#7358a0", "controlled":"#007568"}
LABELS = {"baseline":"Original", "timing_only":"Speed limits only", "controlled":"Split turn + speed limits"}
INK = "#193347"


def plot(directory):
    with (directory/"traces.csv").open(encoding="utf-8", newline="") as f:
        rows = list(csv.DictReader(f))
    fig, axes = plt.subplots(2, 2, sharex=True, sharey=True, figsize=(13.5, 7.6))
    fig.patch.set_facecolor("#f7f9fa")
    fig.subplots_adjust(left=.089, right=.966, top=.793, bottom=.164, hspace=.36, wspace=.09)
    fig.text(.040, .931, "M08   /   Pad alignment during a carried turn", color=INK, size=20, weight="bold")
    fig.text(.041, .876, "Four development cases    •    Orientation and load gates unchanged    •    PyBullet at 400 Hz",
             color="#49616e", size=12)
    seeds = sorted({int(r["seed"]) for r in rows})
    for ax, seed in zip(axes.flat, seeds, strict=True):
        ax.set_facecolor("#f7f9fa")
        ax.set_ylim(.80, 1.017)
        ax.set_yticks([.80, .84, .88, .92, .96, 1.00])
        ax.spines[:].set_visible(False)
        ax.grid(axis="y", color="#dbe6eb", lw=.8, zorder=-1)
        ax.tick_params(colors="#4a6777", length=0, pad=8)
        ax.axhline(.88, color=INK, linestyle=(0,(4,4)), lw=1.)
        ax.set_title(f"Seed {seed}", color=INK, fontsize=12, loc="left", pad=7)
        for strategy, color in COLORS.items():
            group = [r for r in rows if int(r["seed"]) == seed and r["strategy"] == strategy]
            ticks = np.array([float(r["ms"]) for r in group])/1000
            cosine = [min(float(r["cosMinus"]), float(r["cosPlus"]))
                      if r["cosMinus"] and r["cosPlus"] else np.nan for r in group]
            ax.plot(ticks, cosine, color=color, lw=2., alpha=.89, label=LABELS[strategy])
            ax.plot(ticks[-1], cosine[-1], marker="o", color=color, markersize=6.)
    fig.legend(*axes[0,0].get_legend_handles_labels(), loc="lower center", ncol=3,
               frameon=False, bbox_to_anchor=(.50, .064), fontsize=11)
    fig.text(.017, .47, "Minimum pad alignment cosine", rotation=90, va="center", color=INK, size=11)
    fig.text(.968, .027, "Time in seconds from trial start. Dots mark the end of carriage or a protective stop. Dashed line marks 0.88.",
             color="#49616e", size=10, ha="right")
    fig.savefig(directory/"alignment.png", dpi=135)
    plt.close(fig)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    plot(parser.parse_args().directory)
