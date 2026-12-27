from soft import simulate
from trial import dump, revision
from itertools import product
import random
import sys
from pathlib import Path


def run(dest):
    dest = Path(dest)
    dest.mkdir(parents=True, exist_ok=True)
    grid = [
        simulate(kind, n=n, sub=s, material=m, record=False)[1]
        for kind, n, s, m in product(
            ["sponge", "towel", "page", "rope"], [3, 4], [1, 2], range(3)
        )
    ]
    dump(
        dest / "grid.json",
        dict(
            sha=revision(),
            results=grid,
            fold=simulate("towel", fold=True, record=False)[1],
        ),
    )
    for part, seeds in [("dev", range(20)), ("test", range(62000, 62100))]:
        pairs = []
        for seed in seeds:
            rng = random.Random(seed)
            cfg = dict(
                n=rng.choice([3, 4]),
                material=rng.randrange(3),
                depth=rng.uniform(0.01, 0.018),
            )
            pair = [simulate(baseline=b, record=False, **cfg)[1] for b in [True, False]]
            pairs.append(dict(seed=seed, depth=cfg["depth"], model=pair))
            if len(pairs) % 10 == 0:
                dump(dest / (part + ".json"), dict(sha=revision(), pairs=pairs))
                print(part, len(pairs), flush=True)


if __name__ == "__main__":
    run(sys.argv[1])
