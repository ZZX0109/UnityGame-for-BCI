"""Pair manual script, sampled feedback and a separate simulator-state reference."""

import math
import random
import sys
from dexterity import GOAL, Palm, input_at
from trial import dump, revision


def correction(reading, goal):
    if not math.isfinite(reading):
        return None
    return max(-2.0, min(2.0, goal - reading))


def measure(seed, name):
    rng = random.Random(seed)
    start = rng.choice([-60, 45, 90]) if name == "key" else 0
    err = rng.uniform(-0.35, 0.35)
    trace = [rng.gauss(0, 2.0) for _ in range(32)]
    output = []
    for mode in ["manual", "sensed", "oracle"]:
        p = Palm(name, start)
        observed = float(start)
        for i in range(32):
            u = input_at(name, i, start, error=err)
            if i >= 20 and mode != "manual":
                u["aid"] = correction(observed, GOAL[name])
            p.step(i, **u)
            if p.stop:
                break
            observed = p.obj.angle + (trace[i] if mode == "sensed" else 0.0)
        output.append(
            dict(
                mode=mode,
                ok=p.score(),
                error=abs(p.obj.angle - GOAL[name]),
                aid=p.aid,
                stop=p.stop,
            )
        )
    return dict(seed=seed, start=start, rate_error=err, scored=output)


if __name__ == "__main__":
    result = dict(sha=revision())
    for part, seeds in [("dev", range(300, 320)), ("test", range(66000, 66100))]:
        result[part] = {
            k: [measure(i, k) for i in seeds] for k in ["key", "pen", "coin"]
        }
        dump(sys.argv[1], result)
