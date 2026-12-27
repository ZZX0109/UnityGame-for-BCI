"""Render an actual DIRECT replay; do not insert artist-created trajectory samples."""
import argparse
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import Circle
import numpy as np
import pybullet as pb

from arm import batch_fk
from dynamics import simulate
from task import route, generate, BLOCK_RADIUS

NAVY = "#102d42"
TEAL = "#007e75"
RED = "#b93849"
MUTED = "#4a6375"
GOLD = "#bd6710"
PAPER = "#f3f7f8"


def capture():
    view = pb.computeViewMatrix([1.12, -.75, .71], [.225, .0, .234], [0., 0., 1.])
    proj = pb.computeProjectionMatrixFOV(37, 1.4, .02, 3.)
    return np.asarray(pb.getCameraImage(
        756, 540, view, proj, lightDirection=[-2., -3., 5.], lightDistance=3.,
        shadow=1, lightAmbientCoeff=.54, lightDiffuseCoeff=.58, lightSpecularCoeff=.08,
        renderer=pb.ER_TINY_RENDERER)[2]).reshape(540, 756, 4)


def make_figure(plan, file):
    events = [m for m in plan.moves if m.phase in ("close", "detour", "release")]
    if plan.route != "over":
        raise ValueError("the elevation figure needs a vertical detour")
    close, up, across, down = events
    shots = [close.start_time+close.duration-.04, across.start_time+.5*across.duration,
             down.start_time+down.duration-.02]
    records, frames = [], []

    def log(t, phase, tcp, obj, left, right, state, obstacle):
        records.append((t, *tcp, *obj, left, right, *(s[3] for s in state[:6])))
        if len(frames) < 3 and t >= shots[len(frames)]:
            frames.append((t, capture()))

    client = pb.connect(pb.DIRECT)
    try:
        result = simulate(plan, observe=log)
    finally:
        pb.disconnect(client)
    if result["event"] != "placed" or len(frames) != 3:
        raise ValueError(result)
    data = np.asarray(records)
    fig = plt.figure(figsize=(14, 8.6), facecolor=PAPER)
    fig.text(.044, .929, "M08   /   A moving obstacle interrupts the transfer",
             fontsize=22, weight="bold", color=NAVY)
    fig.text(.045, .889, "Generic 6R arm     •     PyBullet rigid-body simulation     •     "
             f"Seed {plan.task.seed}     •     {result['massG']:.1f} g cylinder", fontsize=12, color=MUTED)
    labels = ["Bilateral contact", "Vertical detour", "Release on table"]
    for i, (t, img) in enumerate(frames):
        x = .045 + i*.309
        ax = fig.add_axes([x, .520, .292, .334])
        ax.imshow(img)
        ax.axis("off")
        fig.text(x, .482, labels[i], fontsize=13, color=NAVY, weight="bold")
        fig.text(x+.288, .482, f"{t:.2f} s", color=MUTED, ha="right", fontsize=12)
    path = fig.add_axes([.095, .135, .377, .246])
    force = fig.add_axes([.573, .135, .375, .246])
    for ax in (path, force):
        ax.set_facecolor(PAPER)
        ax.spines[["top", "left", "right"]].set_visible(False)
        ax.spines["bottom"].set_color("#ccdbde")
        ax.tick_params(colors=MUTED, length=0, pad=6)
        ax.grid(axis="y", color="#d7e3e6")
        ax.set_axisbelow(True)
    fig.text(.044, .408, "Payload centre and planned shortcut", color=NAVY, fontsize=14, weight="bold")
    fig.text(.532, .408, "Simulated jaw loads", color=NAVY, fontsize=14, weight="bold")
    shortcut = np.linspace(up.start, next(m.end for m in plan.moves if m.phase=="transfer"), 100)
    rejected = batch_fk(shortcut)[3]
    path.plot(1000*rejected[:, 1], 1000*rejected[:, 2], "--", color=RED, lw=1.8, label="Rejected")
    path.add_patch(Circle(1000*plan.blocker[1:], BLOCK_RADIUS*1000, color=RED, alpha=.18))
    path.plot(data[:, 5]*1000, data[:, 6]*1000, color=TEAL, lw=2.5, label="Executed")
    path.set_ylabel("Height Z  (mm)", color=MUTED)
    path.set_xlabel("Lateral position Y  (mm)", color=MUTED)
    path.set_ylim(0., 450.)
    path.legend(frameon=False, loc="lower center", ncol=2, fontsize=10)
    force.plot(data[:, 0], data[:, 7], color=TEAL, lw=2.2, label="Negative X pad")
    force.plot(data[:, 0], data[:, 8], color=GOLD, lw=1.6, ls="--", label="Positive X pad")
    force.axvspan(plan.trigger, across.start_time+across.duration, color="#bbdce1", alpha=.52)
    force.set_xlabel("Simulation time  (s)", color=MUTED)
    force.set_ylabel("Normal force  (N)", color=MUTED)
    force.set_ylim(-.3, max(13., np.max(data[:, 7:9])*1.18))
    force.legend(frameon=False, loc="lower center", ncol=2, fontsize=10)
    fig.text(.045, .027, "Red disk shows the obstacle projected onto YZ. The shaded interval covers "
             "the detour. Curves are sampled at 50 Hz with phase endpoints.", fontsize=10, color=MUTED)
    fig.savefig(file, dpi=130)
    plt.close(fig)
    print(result)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("figure", type=Path)
    args = parser.parse_args()
    make_figure(route(generate(10001)), args.figure)
