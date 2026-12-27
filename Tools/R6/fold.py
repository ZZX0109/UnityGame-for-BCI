"""Two-corner hem fold, with non-adjacent node contact. The original one-corner study remains a failure."""

from soft import Net, norm, unit
from trial import Trial, dump, revision
import numpy as np


class Cloth(Net):
    def __init__(self, n=7, material=2, sub=4):
        super().__init__("towel", n, material, sub)
        i, j = np.triu_indices(len(self.x), 1)
        distant = (abs(i // n - j // n) > 1) | (abs(i % n - j % n) > 1)
        self.left, self.right = i[distant], j[distant]

    def separate(self, w):
        # Each pair shares its correction in proportion to inverse mass.
        a, b = self.left, self.right
        q = self.x[b] - self.x[a]
        d2 = np.einsum("ij,ij->i", q, q)
        active = d2 < (2 * self.thick) ** 2
        if not np.any(active):
            return
        i = a[active]
        j = b[active]
        n = unit(q[active])
        n[d2[active] < 1e-18] = [0, 1, 0]
        delta = (2 * self.thick - np.sqrt(d2[active])) / np.maximum(w[i] + w[j], 1.0e-9)
        np.add.at(self.x, i, -n * (w[i] * delta)[:, None])
        np.add.at(self.x, j, n * (w[j] * delta)[:, None])

    def metrics(self):
        x = self.x[self.grid[:, 0, :]]
        pairs = norm(x[: self.n // 2, :, ::2] - x[::-1][: self.n // 2, :, ::2])
        nonbend = ~self.bend
        stretch = (
            norm(self.x[self.a[nonbend]] - self.x[self.b[nonbend]]) / self.rest[nonbend]
        )
        return dict(
            overlap=float(np.mean(pairs < 0.025)),
            stretch=float(np.max(abs(stretch - 1))),
            collision=float(
                max(
                    0,
                    2 * self.thick - min(norm(self.x[self.left] - self.x[self.right])),
                )
            ),
        )


def fold_step(net, i, duration=90, offset=0.0, valid=True, single=False, asym=0.0):
    if i == 0:
        for s, j in [("L", 0), ("R", -1)]:
            if single and s == "L":
                continue
            k = net.grid[-1, 0, j]
            net.grip(s, int(k), net.x[k])
    if i >= duration + 10:
        net.pins.clear()
    t = min(1, i / duration)
    targets = {
        s: np.array(
            [
                0.1 + 0.1 * np.cos(t * np.pi) + offset * t,
                0.003
                + (0.1 + (asym if s == "R" else 0)) * np.sin(t * np.pi)
                + 0.006 * t,
                net.base[j, 2],
            ]
        )
        for s, (j, _) in net.pins.items()
    }
    return net.step(targets, valid=valid)


def run(fault=False, base=False, record=True, duration=90, offset=0):
    net = Cloth(sub=2 if base else 4)
    tr = Trial("C", "fold", condition="loss" if fault else "two corners")
    peak = 0
    for i in range(duration + 70):
        fold_step(net, i, duration, offset, not (fault and i == 30))
        metrics = net.metrics()
        peak = max(peak, metrics["collision"])
        if record:
            tr.log(
                i * 1000 / 60,
                dict(net.state(), **metrics),
                "STOP" if net.stop else "fold",
                net.stop,
                action=list(net.pins),
                assist="one-way",
            )
        if net.stop:
            break
    ok = (
        not net.stop
        and not net.pins
        and metrics["overlap"] > 0.5
        and metrics["stretch"] <= 0.1
        and peak <= 0.003
    )
    if record and not net.stop:
        tr.finish("success" if ok else "failed", "fold_unstable")
    return tr, dict(**metrics, peak=peak, ok=bool(ok))


def study(dest):
    import random

    result = dict(sha=revision(), dev=[], test=[])
    for part, seeds in [("dev", range(140, 160)), ("test", range(64000, 64100))]:
        for seed in seeds:
            rng = random.Random(seed)
            duration = rng.randint(78, 102)
            offset = rng.uniform(-0.008, 0.008)
            result[part].append(
                dict(
                    seed=seed,
                    duration=duration,
                    offset=offset,
                    pair=[
                        run(base=b, record=False, duration=duration, offset=offset)[1]
                        for b in [True, False]
                    ],
                )
            )
            if len(result[part]) % 10 == 0:
                dump(dest, result)
                print(part, seed, flush=True)


if __name__ == "__main__":
    import sys

    study(sys.argv[1])
