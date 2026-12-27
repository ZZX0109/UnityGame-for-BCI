"""Plot the stored M08 rigid-body trial measurements without re-running physics."""
import argparse
import csv
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

from render import NAVY, TEAL, MUTED, PAPER, GOLD, RED


def plot(table, output):
    with table.open(encoding="utf-8", newline="") as src:
        data = list(csv.DictReader(src))
    primary = [r for r in data if r["mode"] == "normal"]
    paused = [r for r in data if r["mode"] == "cancel"]
    baseline = {int(r["seed"]): r for r in paused if r["sync"] == "False"}
    coupled = {int(r["seed"]): r for r in paused if r["sync"] == "True"}
    if not coupled or baseline.keys() != coupled.keys():
        raise ValueError("need matching paused trials")
    placed = sum(r["event"] == "placed" for r in primary)
    fig = plt.figure(figsize=(13., 6.), facecolor=PAPER)
    fig.text(.048, .893, "M08   /   Placement accuracy and drift during a pause",
             fontsize=20, weight="bold", color=NAVY)
    fig.text(.049, .826, "Free rigid bodies     •     400 Hz     •     "
             f"{placed}/{len(primary)} successful placements     •     {len(coupled)} paired pauses",
             fontsize=12, color=MUTED)
    error = fig.add_axes([.105, .228, .35, .457])
    drift = fig.add_axes([.585, .228, .36, .457])
    for ax in (error, drift):
        ax.set_facecolor(PAPER)
        ax.spines[["top", "left", "right"]].set_visible(False)
        ax.spines["bottom"].set_color("#ccdbde")
        ax.tick_params(colors=MUTED, length=0, pad=6)
        ax.grid(axis="y", color="#d7e3e6")
        ax.set_axisbelow(True)
    fig.text(.05, .733, "Target error after release", fontsize=13, color=NAVY, weight="bold")
    fig.text(.529, .733, "Peak centre displacement over 1.5 seconds", fontsize=13,
             color=NAVY, weight="bold")
    for name, color in (("box", TEAL), ("cylinder", GOLD)):
        group = [r for r in primary if r["shape"] == name and r["goalErrorMm"]]
        values = [float(r["goalErrorMm"]) for r in group]
        error.scatter([float(r["massG"]) for r in group], values, s=14,
                      alpha=.73, c=color, edgecolors="none", label=f"{name}   n={len(group)}")
    error.set_ylim(bottom=0.)
    error.legend(frameon=False, fontsize=10, ncol=2)
    error.set_xlabel("Mass  (g)", color=MUTED)
    error.set_ylabel("Error  (mm)", color=MUTED)
    for group, color, label in ((baseline, GOLD, "Independent pads"), (coupled, TEAL, "Coupled pads")):
        seeds = sorted(group)
        x = np.array(seeds)-min(seeds)
        values = [float(group[i]["pauseDriftMm"]) if group[i]["pauseDriftMm"] else np.nan for i in seeds]
        drift.scatter(x, values, c=color, s=19, label=label)
    drift.set_yscale("log")
    drift.axhline(3., color=RED, linestyle="--", lw=1.4)
    drift.legend(loc="lower left", frameon=False, fontsize=10, ncol=2)
    drift.set_ylim(bottom=.001)
    drift.set_xlabel(f"Seed offset from {min(coupled)}", color=MUTED)
    drift.set_ylabel("Drift  (mm, log scale)", color=MUTED)
    fig.text(.048, .055, "Left panel includes only trials reaching the final support check. "
             "Right panel uses the same payload and input in each pair. Dashed line marks 3 mm.",
             color=MUTED, fontsize=10)
    fig.savefig(output, dpi=130)
    plt.close(fig)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("folder", type=Path)
    folder = cli.parse_args().folder
    plot(folder/"trials.csv", folder/"paired.png")
