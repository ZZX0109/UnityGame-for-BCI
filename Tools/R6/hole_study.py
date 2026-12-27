"""Paired proxy and mesh, keeping geometric passage separate from a strain diagnostic."""

from pathlib import Path
from collections import Counter
import random, sys
from fabric import rim
from historical import digest, pairs
from trial import ROOT, revision, dump


def run(dest):
    path = Path(dest).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("external only")
    path.mkdir(exist_ok=False)
    arms = ["proxy", "deform", "cloth"]
    rows = []
    seen = set()
    for seed in range(92000, 92100):
        offset = random.Random(seed + 1304).uniform(-0.009, 0.009)
        h = digest([offset])
        if h in seen:
            raise ValueError("duplicate")
        seen.add(h)
        group = [rim(offset, m) for m in arms]
        dump(
            path / f"hole-{seed}.json",
            dict(
                sha=revision(),
                seed=seed,
                input_hash=h,
                offset=offset,
                arms=arms,
                rows=group,
            ),
        )
        rows.append(group)
        if seed % 10 == 9:
            print(seed, flush=True)
    # Compare only common outcomes. The strain screen is exclusive to the mesh.
    common = [
        [dict(r, ok=r["ok"] or r["reason"] == "strain") for r in group]
        for group in rows
    ]
    result = pairs(common, arms)
    for row in result:
        for name in ("regressions", "recovered"):
            row[name] = [92000 + i for i in row[name]]
    cases = []
    for offset, fault in [
        (0, ""),
        (0.009, ""),
        (0.021, ""),
        (-0.03, ""),
        (0.05, ""),
    ] + [(0, k) for k in ("back", "partial", "support", "reverse", "late_loss")]:
        for mode in arms:
            trace = []
            v = rim(offset, mode, fault, trace)
            if not fault and offset == 0 and not v["ok"]:
                raise ValueError(mode)
            if (fault or abs(offset) > 0.02) and v["ok"]:
                raise ValueError((offset, mode, fault))
            cases.append(dict(offset=offset, fault=fault, mode=mode, **v))
            if mode == "cloth":
                dump(path / f"trace-{len(cases)}.json", trace)
    dump(
        path / "hole.json",
        dict(
            sha=revision(),
            cmd=sys.argv,
            arms=arms,
            n=len(rows),
            common_geometry=result,
            diagnostic=Counter(g[2]["reason"] or "completed" for g in rows),
            max_strain=max(g[2]["max_strain"] for g in rows),
            boundary=cases,
        ),
    )


if __name__ == "__main__":
    run(sys.argv[1])
