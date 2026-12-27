"""Regression diagnostics only. Distinguish attainable wrist precision from leg observability."""

from pathlib import Path
import sys
import numpy as np
from gait import TravelIK, SupportIK
from sparse import evaluate, calibration
from body import MASKS, length
from trial import dump, revision
from mask_audit import study


def ambiguity():
    # Identical stationary upper-body measurements. Rotate both segments
    # in the sagittal plane with symmetric forward and backward leg swing. No change of bone lengths.
    ans = []
    for mask in MASKS[:2]:
        obs = dict(
            zip(
                mask,
                [
                    np.array(x)
                    for x in [
                        [0, 1.62, 0.09],
                        [0.21, 0.85, 0],
                        [-0.21, 0.85, 0],
                        [0, 0.97, 0],
                    ]
                ],
            )
        )
        s = TravelIK(calibration([obs]))
        j = s.solve(obs)["joints"]
        for spread in (5, 15, 20, 30):
            theta = np.radians(spread)

            def solution(sign):
                q = {k: v.copy() for k, v in j.items()}
                for i, k in enumerate("LR"):
                    hip = q[k + "hip"]
                    # Knee flexion 20 degrees, feet at equal height in both solutions.
                    direction = lambda a: np.array([0.0, -np.cos(a), np.sin(a)])
                    pitch = (1 - 2 * i) * sign * theta
                    q[k + "knee"] = hip + s.p.thigh[i] * direction(
                        pitch + np.radians(10)
                    )
                    q[k + "ankle"] = q[k + "knee"] + s.p.shin[i] * direction(
                        pitch - np.radians(10)
                    )
                    q[k + "toe"] = q[k + "ankle"] + np.array([0, -0.06, 0.18])
                return q

            a, b = solution(-1), solution(1)
            ans.append(
                dict(
                    mask=len(mask),
                    pitch=spread,
                    one_frame_bound_mm=sum(
                        length(a[k] - b[k])
                        for k in a
                        if k not in mask and not k.endswith("heel")
                    )
                    * 500
                    / (20 - len(mask)),
                    visible=max(length(a[k] - b[k]) for k in mask),
                    ankle_separation_mm=length(a["Lankle"] - b["Lankle"]) * 1000,
                )
            )
    return ans


if __name__ == "__main__":
    folder = Path(sys.argv[1])
    extra = [
        ("dynamic", SupportIK),
        ("travel", lambda cfg: TravelIK(cfg, stance=False)),
        ("stance", TravelIK),
    ]
    rows = {
        code: evaluate(folder, code, include_old=False, extra=extra)
        for code in ["01", "11"]
    }
    dump(
        sys.argv[2],
        dict(
            sha=revision(),
            motions=rows,
            faults=study(folder, factory=TravelIK),
            geometry=ambiguity(),
        ),
    )
