"""Replay a held-out interval with measured positions masked and temporary synthetic loss."""

import sys
from pathlib import Path
import numpy as np
from mocap import frames, MAP
from sparse import Sparse, calibration, cuff
from body import MASKS
from trial import dump, revision


def study(folder, *, landmarks=True, factory=None):
    out = []
    for code in ["01", "11"]:
        raw = list(frames(folder / (code + ".asf"), folder / (code + "_01.amc")))
        for mask in MASKS:
            visible = lambda q: {
                MAP[k]: v.copy() for k, v in q.items() if MAP.get(k) in mask
            }
            cfg = calibration([visible(z) for z in raw[:10]])
            for fault, bad in [("brief", 3), ("long", 18), ("swap", 5), ("weak", 6)]:
                model = factory(cfg) if factory else Sparse(cfg, landmarks=landmarks)
                a = 40
                end = a + bad
                recovered = None
                unsafe = 0
                shown = 0
                reasons = set()
                after = set()
                before = False
                for k, q in enumerate(raw[10:150], 10):
                    o = visible(q)
                    confidence = 1.0
                    if a <= k < end:
                        if fault == "weak":
                            confidence = 0.15
                        elif fault == "swap":
                            o["Lwrist"], o["Rwrist"] = o["Rwrist"], o["Lwrist"]
                        else:
                            o = {}
                    # Synthetic 100 Hz stress clock, not a claim about capture frequency.
                    f = model.feed(k * 10, o, confidence)
                    if a <= k < end:
                        unsafe += int(f["control"])
                        shown += int(f["display"] is not None)
                        reasons.add(f["reason"])
                    if k == a - 1:
                        before = f["control"]
                    if k >= end:
                        after.add(f["reason"])
                    if k >= end and f["control"]:
                        recovered = (k - end) * 10
                        break
                out.append(
                    dict(
                        code=code,
                        mask=len(mask),
                        fault=fault,
                        untrusted_enabled=unsafe,
                        display=shown,
                        recovery_ms=recovered,
                        reasons=sorted(reasons),
                        before=before,
                        after=sorted(after),
                    )
                )
    return dict(sha=revision(), sample_ms=10, rows=out)


if __name__ == "__main__":
    dump(sys.argv[2], study(Path(sys.argv[1])))
