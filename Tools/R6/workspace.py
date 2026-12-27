"""Export a planar forward-kinematics workspace overlay and actual simulator paths."""

import sys
from pathlib import Path
import numpy as np
from exo import Plant, simulate, TARGETS
from trial import revision


def build(out):
    p = Plant()

    def project(v):
        return f"{297 + v[2] * 690:.1f},{410 - (v[1] - p.anchor[1]) * 690:.1f}"

    def circle(pt, r, color):
        return '<circle cx="{}" cy="{}" r="{}" fill="{}"/>'.format(
            *project(pt).split(","), r, color
        )

    def text(x, y, v, c="#eefafa", font=16):
        return f'<text x="{x}" y="{y}" fill="{c}" font-size="{font}">{v}</text>'

    lines = [
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 960 900" font-family="sans-serif"><rect width="960" height="900" fill="#10292f"/>',
        text(42, 44, "R6   /   右腕工作空间与仿真轨迹", font=27),
        text(
            42,
            76,
            "侧视图   肩 0–100° · 肘 0–145° · 每 2.5° 采样 · 不含碰撞筛选",
            "#aad4d0",
        ),
    ]
    for a in np.arange(0, 100.1, 2.5):
        for e in np.arange(0, 145.1, 2.5):
            lines.append(circle(p.geometry(np.deg2rad([a, e]))[1], 1.45, "#416a73"))
    lines.append(circle(p.anchor, 7, "white"))
    for t, angles in TARGETS.items():
        pt = p.geometry(np.deg2rad(angles))[1]
        x, y = map(float, project(pt).split(","))
        lines.extend([circle(pt, 6, "#f5b552"), text(x + 12, y + 3, t, "#f5b552")])
    for i, (m, c) in enumerate(
        [("none", "#ff886b"), ("fixed", "#83bdff"), ("need", "#68e3b8")]
    ):
        tr, metrics = simulate(m, "mid")
        pts = " ".join(project(f["state"]["wrist"]) for f in tr.frames)
        lines.append(
            f'<polyline fill="none" points="{pts}" stroke="{c}" stroke-width="3"/>'
        )
        lines.append(
            text(45, 156 + i * 32, f"{m}   {1000 * metrics['error']:.1f} mm", c)
        )
    lines.extend(
        [
            text(
                41,
                851,
                "同一 mid 目标 · 预设输入 88% · 线条为腕部轨迹，右上区域为可达点投影",
                font=15,
            ),
            text(41, 879, revision(), "#84abae", 13),
            "</svg>",
        ]
    )
    Path(out).write_text("\n".join(lines) + "\n", encoding="utf8")


if __name__ == "__main__":
    build(sys.argv[1])
