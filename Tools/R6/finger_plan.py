"""D15 supplemental 3D contact actions. The decision function gets no scoring truth."""

import math, random
import numpy as np
from rigid import Rigid, pads, rot, norm
from trial import finite


def decide(observed, contact, drift, confidence, budget, closing=True):
    if not closing or confidence < 0.7 or not finite([observed, drift]) or budget <= 0:
        return None
    valid = {
        z["source"].split(":")[1]
        for z in contact
        if z["confidence"] >= 0.7 and z["gap"] <= 0
    }
    if not ("thumb" in valid and valid & {"index", "middle", "ring"}):
        return None
    # Predict rolling at the two sides from pad arc length. Roll and
    # normal-force redistribution are separate controls.
    rows = []
    for name, weights, extra, cost in [
        ("thumb", [1, 0.7, 0.7, 0], 0, 0.30),
        ("index", [0.85, 1, 0.83, 0], 0, 0.24),
        ("support", [0.6, 0.64, 0.64, 0.64], 1, 0.11),
        ("wrist", [1, 1, 1, 1], 0, 0.6),
    ]:
        if "index" not in valid and name != "support":
            continue
        if "middle" not in valid and name == "index":
            continue
        delta = np.clip(-observed, -min(2, budget), min(2, budget))
        finger = delta * np.array(weights)
        predicted = 0.5 * (finger[0] + np.mean(finger[1:3]))
        risk = drift * 80 * abs(predicted) * (0.5 if extra else 1.0)
        mismatch = max(abs(finger[:3] - predicted))
        collision = any(v["gap"] < -0.00265 for v in contact)
        score = (
            abs(observed + predicted)
            + risk
            + 0.45 * cost
            + 0.4 * mismatch
            + int(collision and not extra) * 3
            + 0.12 / (0.1 + abs(predicted))
        )
        rows.append((score, name, finger, extra))
    return min(rows, key=lambda x: x[0])


def test(seed, mode, loss=False, trace=None):
    gen = random.Random(seed + 8190)
    b = Rigid(angle=gen.uniform(-46, -24))
    origin = b.p.copy()
    angles = np.zeros(4)
    wrist = 0
    aux = 0
    count = {}
    peak = 0
    slip = []
    sensed = []
    swapped = False
    previous_hold = False
    apply = mode in ("plan", "guard")
    rate = gen.uniform(0.6, 1.12)
    for k in range(94):
        noise = gen.gauss(0, 0.8)
        sensed.append(round(b.angle, 1) + noise + 0.3)
        manual = rate if 15 <= k < 45 else 0.0
        hint = ""
        # A one-sample loss of ownership may still have a trusted opposing pair.
        # Offer support before checking the angle deadband. Never assign an owner.
        if (
            mode == "guard"
            and not swapped
            and 45 <= k < 86
            and (b.owner or previous_hold)
            and b.slip < 0.004
            and b.phase in ("hold", "slip", "regrasp")
        ):
            present = {
                v["source"].split(":")[1]
                for v in b.graph
                if v["confidence"] >= 0.7 and -0.00265 <= v["gap"] <= 0
            }
            if "index" not in present and {"thumb", "middle"} <= present:
                angles[3] = 0.5 * (angles[1] + angles[2])
                swapped = True
                hint = "brace"
                count["brace"] = 1
        previous_hold = bool(b.owner)
        if b.owner and 45 <= k < 86 and abs(sensed[-3]) > 1.25:
            q = decide(sensed[-3], b.graph, b.slip, 0.95, 50 - aux)
            if q and mode != "manual":
                _, hint, cmd, add = q
                if apply:
                    peak = max(peak, max(abs(cmd)))
                    aux += max(abs(cmd))
                    if hint == "wrist":
                        wrist += cmd[0]
                    else:
                        angles += cmd
                    if add and not swapped:
                        angles[3] = (angles[1] + angles[2]) / 2
                        swapped = True
                    count[hint] = count.get(hint, 0) + 1
        angles += manual
        center = origin + [0, 0.035 * np.clip((k - 7) / 24, 0, 1), 0]
        j = pads(center, 0, b.r, "key", mode="wrap" if swapped else "tripod")
        for i, a in zip([4, 9, 14, 19], angles):
            if i == 19 and not swapped:
                continue
            j[i] = center + rot((a + wrist) * b.r / (b.r + 0.007)) @ (j[i] - center)
        if loss and 46 <= k < 53:
            j[9, 2] += 0.3
        b.step({"R": (j, 0.98)}, True, apply)
        if trace is not None:
            trace.append(
                dict(
                    k=k,
                    hint=hint,
                    support=swapped,
                    applied_deg=angles.copy(),
                    wrist=wrist,
                    state=b.snapshot(),
                )
            )
        if b.reason:
            break
    ok = bool(
        b.owner
        and abs(b.angle) <= 5
        and b.slip <= 0.008
        and not b.reason
        and b.p[1] - origin[1] > 0.025
    )
    return dict(
        ok=ok,
        angle=b.angle,
        mm=b.slip * 1000,
        peak=peak,
        aid=aux,
        budget=50,
        actions=count,
        reason=(
            ""
            if ok
            else b.reason or ("angle" if abs(b.angle) > 5 else "slip_or_contact")
        ),
    )


def study(path, confirm):
    from pathlib import Path
    from historical import pairs
    from trial import dump, revision

    path = Path(path)
    path.mkdir(exist_ok=False)
    names = ["manual", "hint", "plan"]
    tab = []
    for i in range(76000, 76100) if confirm else range(71000, 71020):
        row = [test(i, a, i % 2 == 1) for a in names]
        tab.append(row)
        dump(
            path / f"roll-{i}.json",
            dict(sha=revision(), seed=i, loss=i % 2 == 1, arms=names, rows=row),
        )
    dump(
        path / "search.json",
        dict(
            sha=revision(),
            paired=pairs(tab, names),
            actions={
                a: sum(r[2]["actions"].get(a, 0) for r in tab)
                for a in ["wrist", "thumb", "index", "support"]
            },
            max_step=max(r[2]["peak"] for r in tab),
        ),
    )


if __name__ == "__main__":
    import sys

    study(sys.argv[1], sys.argv[2] == "confirm")
