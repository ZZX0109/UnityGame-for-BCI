"""Two hinged panels, independent solvers. The gripper may catch either or both."""

import random
import sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from soft import Net, norm, np
from trial import dump, revision


def first_contact(corners, probe, radius=0.012):
    """Intersect a pad descending along -Y with eligible corners. No layer identity."""
    hits = []
    for i, p in enumerate(corners):
        q = p - probe
        if not np.isfinite(q).all() or q @ q > radius**2:
            continue
        planar = q[0] ** 2 + q[2] ** 2
        hits.append((-(p[1] + np.sqrt(max(0.0, radius**2 - planar))), planar, i))
    return min(hits)[2] if hits else None


def sweep_hit(corners, probe, radius=0.012):
    """Descending rounded pad from +20 to -3 mm. Return earliest actual contact and hit pose."""
    hits = []
    for i, q in enumerate(corners):
        delta = q - probe
        if not np.isfinite(delta).all():
            continue
        planar = delta[0] ** 2 + delta[2] ** 2
        if planar > radius**2:
            continue
        y = delta[1] + np.sqrt(radius**2 - planar)
        if -0.003 <= y <= 0.020:
            hits.append((-y, planar, i))
    if not hits:
        return None, probe
    a, _, idx = min(hits)
    # Just inside the contact tolerance (0.1 micrometre).
    return idx, probe + [0, -a - 1e-7, 0]


def turn(
    seed,
    nearest=True,
    loss=None,
    material_contact=False,
    *,
    approach=False,
    sweep=False,
    retry=False,
    inputs=None,
    trace=None,
):
    rng = random.Random(seed)
    dx, dy, spacing = (
        rng.uniform(-0.012, 0.012),
        rng.uniform(-0.006, 0.006),
        rng.uniform(0.002, 0.010),
    )
    if inputs is not None:
        dx, dy, spacing, _, _ = inputs
    top, bottom = Net("page"), Net("page")
    top.x[:, 1] += 0.004
    bottom.x[:, 0] -= spacing
    tips = {}
    retries = 0
    for hand, idx in (("L", 0), ("R", -1)):
        j = int(top.grid[-1, 0, idx])
        probe = top.x[j] + [dx, dy, 0.0]
        order = sorted((top, bottom), key=lambda p: norm(p.x[j] - probe))
        if sweep:
            corners = [s.x[j] for s in order]
            hit, contact = sweep_hit(corners, probe)
            # If contact occurs near or ahead of the apex, try one outward re-approach.
            # Use the first contact's horizontal normal, never the sheet identity.
            if retry and hit is not None and corners[hit][0] - contact[0] >= -0.004:
                hit, contact = sweep_hit(corners, probe + [0.005, 0, 0])
                retries += 1
            probe = contact
            order = [] if hit is None else [order[hit]]
        elif approach:
            idx = first_contact([s.x[j] for s in order], probe)
            order = [] if idx is None else [order[idx]]
        for p in order[:1] if nearest else order:
            if p.grip(hand, j, probe):
                tips[p, hand] = p.x[j].copy()
    caught = [len(p.pins) for p in (top, bottom)]
    double = False
    thick = rng.uniform(0.001, 0.004)
    friction = rng.uniform(0.1, 0.55)
    if inputs is not None:
        thick, friction = inputs[3:]
    peak = 0.0
    def sample(k, stop):
        if trace is not None:
            trace.append((
                [k, int(stop), *caught, len(top.pins) + len(bottom.pins), retries,
                 int(double), int(k == 85 and not double and top.state()["turned"]), peak],
                np.vstack([top.x, bottom.x]),
            ))

    for i in range(85):
        angle = np.pi * min(1, i / 48)
        for p in (top, bottom):
            if i >= 52:
                p.pins.clear()
            targets = {
                s: tips[p, s] + [0.16 * (np.cos(angle) - 1), 0.16 * np.sin(angle), 0]
                for s in p.pins
            }
            if not p.step(targets, valid=i != loss):
                for q in (top, bottom):
                    q.clear("pair_stop")
                sample(i, True)
                return dict(
                    caught=caught,
                    ok=False,
                    double=double,
                    stop=True,
                    pins=sum(len(q.pins) for q in (top, bottom)),
                )
        if material_contact:
            # Corresponding particle contacts between independently hinged sheets.
            diff = top.x - bottom.x
            dist = norm(diff)
            for j in np.flatnonzero((dist < thick * 2) & (top.w > 0)):
                a, b = (
                    int(j not in [q[0] for q in p.pins.values()]) for p in (top, bottom)
                )
                if not a + b:
                    continue
                depth = 2 * thick - dist[j]
                peak = max(peak, depth)
                normal = diff[j] / dist[j] if dist[j] > 1e-9 else np.array([0, 1.0, 0])
                v = top.v[j] - bottom.v[j]
                t = v - normal * (normal @ v)
                delta = (
                    normal * depth
                    - t * min(1 / 60, friction * depth / max(1e-9, norm(t)))
                ) / (a + b)
                top.x[j] += a * delta
                bottom.x[j] -= b * delta
                top.v[j] += a * delta * 60
                bottom.v[j] -= b * delta * 60
        double |= bool(np.min(bottom.x[bottom.grid[-1, 0, :], 0]) < -0.06)
        sample(i + 1, False)
    return dict(
        caught=caught,
        **({"retries": retries} if retry else {}),
        ok=top.state()["turned"] and not double,
        double=double,
        stop=False,
        contact_model=(
            dict(thickness=thick, mu=friction, peak=peak) if material_contact else None
        ),
        pins=sum(len(p.pins) for p in (top, bottom)),
    )


def pair(seed):
    return dict(seed=seed, both=turn(seed, False), nearest=turn(seed))


def run(dest):
    dest = Path(dest)
    result = dict(sha=revision())
    with ProcessPoolExecutor(3) as pool:
        for split, start, n in [("dev", 400, 20), ("test", 67000, 100)]:
            rows = result[split] = []
            for row in pool.map(pair, range(start, start + n)):
                rows.append(row)
                if len(rows) % 10 == 0:
                    dump(dest, result)
                    print(
                        split,
                        len(rows),
                        [
                            (
                                k,
                                sum(r[k]["ok"] for r in rows),
                                sum(r[k]["double"] for r in rows),
                            )
                            for k in ("both", "nearest")
                        ],
                        flush=True,
                    )


if __name__ == "__main__":
    run(sys.argv[1])
