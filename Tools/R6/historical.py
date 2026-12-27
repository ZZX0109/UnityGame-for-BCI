"""Immutable R6 records. Hash physical inputs before using their paired outcomes."""

import hashlib, json, random, itertools
import numpy as np
from trial import DOC, revision, dump
import links


def digest(obj):
    return hashlib.sha256(
        json.dumps(obj, sort_keys=True, allow_nan=False, separators=(",", ":")).encode()
    ).hexdigest()


def inputs(seed):
    rng = random.Random(seed)
    return dict(
        seed=seed,
        offset=rng.uniform(-0.022, 0.022),
        slot=rng.uniform(-0.007, 0.007),
        error=rng.uniform(-0.24, 0.24),
        grip=rng.uniform(-0.005, 0.005),
        strength=rng.uniform(0.76, 1),
    )


def archived(seed):
    if seed not in range(65000, 65100):
        raise ValueError("R6 test seed required")
    return json.loads((DOC / f"X/test-{(seed-65000)//10*10:02}.json").read_text())[
        "rows"
    ][seed % 10]


def execute(r, k, baseline):
    args = inputs(r["seed"])
    if any(r[key] != value for key, value in args.items()):
        raise ValueError("input drift")
    kw = {
        "x01": dict(offset=r["offset"]),
        "x02": dict(offset=r["slot"], error=r["error"]),
        "x03": dict(offset=r["offset"], grip_shift=r["grip"]),
        "x04": dict(strength=r["strength"]),
        "x05": dict(strength=r["strength"], error=r["error"]),
    }[k]
    return getattr(links, k)(seed=r["seed"], baseline=baseline, **kw)


def pairs(rows, strategies):
    a = np.asarray([[int(v["ok"]) for v in r] for r in rows])
    if a.shape != (len(rows), len(strategies)) or not len(a):
        raise ValueError("incomplete pairs")
    indices = np.random.default_rng(712).integers(len(a), size=(2000, len(a)))
    out = []
    for i, j in itertools.combinations(range(len(strategies)), 2):
        delta = a[:, j] - a[:, i]
        out.append(
            dict(
                pair=[strategies[i], strategies[j]],
                n=len(a),
                before=int(a[:, i].sum()),
                after=int(a[:, j].sum()),
                cells={
                    str(x) + str(y): int(((a[:, i] == x) & (a[:, j] == y)).sum())
                    for x, y in itertools.product([0, 1], repeat=2)
                },
                pp=float(delta.mean() * 100),
                ci95_pp=np.percentile(
                    delta[indices].mean(1) * 100, [2.5, 97.5]
                ).tolist(),
                regressions=np.where(delta < 0)[0].tolist(),
                recovered=np.where(delta > 0)[0].tolist(),
            )
        )
    return out


def audit():
    groups = {}
    hashes = set()
    bad = {}
    for split, start, n in [("dev", 200, 20), ("test", 65000, 100)]:
        files = sorted((DOC / "X").glob(split + "-*.json"))
        if len(files) != n // 10:
            raise ValueError("batch count")
        for b, f in enumerate(files):
            part = json.loads(f.read_text())
            if len(part["rows"]) != 10 or not part["sha"].startswith("b83400ab"):
                raise ValueError("batch provenance")
            for i, r in enumerate(part["rows"]):
                seed = start + b * 10 + i
                cfg = inputs(seed)
                h = digest(list(cfg.values())[1:])
                if h in hashes or any(r[key] != v for key, v in cfg.items()):
                    raise ValueError("duplicate/drift")
                hashes.add(h)
                for k in ("x01", "x02", "x03", "x04", "x05"):
                    if len(r[k]) != 2:
                        raise ValueError("lost strategy")
                    if split == "test":
                        groups.setdefault(k, []).append(r[k])
                        if not r[k][1]["ok"]:
                            bad.setdefault(k, []).append(seed)
    hist = {}
    for f in sorted((DOC / "confirm").glob("test-*.json")):
        v = json.loads(f.read_text())
        key = f.stem[5:]
        names = (
            ["none", "need", "fixed"]
            if key == "F"
            else (
                ["manual", "plan", "hint"]
                if key.startswith("D-")
                else ["baseline", "candidate"]
            )
        )
        hist[key] = pairs(v["rows"], names)
    return dict(
        index="0-based index + 63000 for confirm, +65000 for links",
        hashes=len(hashes),
        links={k: pairs(r, ["control", "experiment"]) for k, r in groups.items()},
        failures=bad,
        overlap=len(set(bad["x04"]) & set(bad["x05"])),
        confirm=hist,
    )


def cases():
    out = []
    for seed in [65000, 65011, 65013, 65002, 65020, 65041]:
        r = archived(seed)
        for k in ["x04", "x05", "x01", "x02", "x03"]:
            tr = execute(r, k, False)
            last = tr.frames[-1]
            prev = r[k][-1]
            if (
                prev["ok"] != (last["outcome"] == "success")
                or prev["ms"] != last["sample_ms"]
            ):
                raise ValueError("outcome drift")
            out.append(
                dict(
                    seed=seed,
                    task=k,
                    config=inputs(seed),
                    hash=digest(inputs(seed)),
                    before=prev,
                    after={
                        z: last[z] for z in ("outcome", "reason", "sample_ms", "phase")
                    },
                )
            )
    return out


if __name__ == "__main__":
    import sys

    dump(sys.argv[1], dict(sha=revision(), audit=audit(), cases=cases()))
