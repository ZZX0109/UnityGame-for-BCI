"""Single-run, paired variant trials. Pool workers only evaluate immutable simulation inputs."""

import random
import sys
from pathlib import Path
from concurrent.futures import ProcessPoolExecutor
from trial import revision, dump
from links import x01, x02, x03, x04, x05


def measure(seed):
    rng = random.Random(seed)
    offset = rng.uniform(-0.022, 0.022)
    slot = rng.uniform(-0.007, 0.007)
    error = rng.uniform(-0.24, 0.24)
    grip = rng.uniform(-0.005, 0.005)
    strength = rng.uniform(0.76, 1)
    out = dict(
        seed=seed, offset=offset, slot=slot, error=error, grip=grip, strength=strength
    )
    for fn, kw in [
        (x01, dict(offset=offset)),
        (x02, dict(offset=slot, error=error)),
        (x03, dict(offset=offset, grip_shift=grip)),
        (x04, dict(strength=strength)),
        (x05, dict(strength=strength, error=error)),
    ]:
        pair = []
        for b in [True, False]:
            tr = fn(seed=seed, baseline=b, **kw)
            last = tr.frames[-1]
            states = [r["state"] for r in tr.frames]
            row = dict(
                ok=last["outcome"] == "success",
                stop=tr.stopped,
                reason=last["reason"],
                ms=last["sample_ms"],
            )
            if fn == x02:
                row.update(
                    regrasp=any(z.get("regrasp") for z in states),
                    insert=any(
                        (z.get("key") or {}).get("depth", 0) >= 0.02 for z in states
                    ),
                )
            if fn == x03:
                row.update(cut=any(z.get("cuts") for z in states))
            if fn in [x04, x05]:
                row.update(
                    work=last["state"]["work_J"], assist_ms=last["state"]["assist_ms"]
                )
            if fn == x05:
                row["phases"] = list(dict.fromkeys(z["phase"] for z in states))
            pair.append(row)
        out[fn.__name__] = pair
    return out


def run(dest):
    dest = Path(dest)
    dest.mkdir(exist_ok=True, parents=True)
    with ProcessPoolExecutor(3) as pool:
        for split, seeds in [("dev", range(200, 220)), ("test", range(65000, 65100))]:
            for i in range(0, len(seeds), 10):
                path = dest / f"{split}-{i:02d}.json"
                rows = list(pool.map(measure, seeds[i : i + 10]))
                dump(path, dict(sha=revision(), rows=rows))
                print(split, i + 10, flush=True)


if __name__ == "__main__":
    run(sys.argv[1])
