"""Reproduce paired successes, regressions and worst cases from stored scene inputs."""

from pathlib import Path
import json, sys
from corner_study import single
from pad_geometry import inputs, verify
from carriage import p, scene_hash
from trial import ROOT, dump, revision


def run(source, output):
    src, dest = Path(source), Path(output).resolve()
    if dest.is_relative_to(ROOT):
        raise ValueError("external only")
    dest.mkdir(exist_ok=False)
    results = {}
    p.connect(p.DIRECT)
    try:
        for batch in ("corner-confirm", "corner-refine", "center"):
            path = src / batch
            summary = json.loads((path / "summary.json").read_text())
            arms = summary["config"]["groups"]["slick"]
            seeds = summary["seeds"]
            if len(set(seeds)) != len(seeds):
                raise ValueError("duplicate seed")
            groups = []
            for k in seeds:
                data = json.loads((path / f"{k}.json").read_text())
                if (
                    data["sha"] != summary["sha"]
                    or scene_hash(k) != data["input_hash"]
                    or data["inputs"] != inputs(k)
                ):
                    raise ValueError("source")
                for g in data["rows"]:
                    if g[0]["condition"] != "slick":
                        continue
                    if [a["variant"] for a in g] != arms:
                        raise ValueError("order")
                    for a in g:
                        verify(a)
                        if (
                            a["seed"] != k
                            or a["mu"] != 0.04
                            or a["mass_g"] != round(inputs(k)["mass"] * 1000, 3)
                        ):
                            raise ValueError("condition")
                    groups.append(g)
            if len(groups) != 3 * len(seeds) or len(
                {(g[0]["seed"], g[0]["mode"]) for g in groups}
            ) != len(groups):
                raise ValueError("missing case")
            heavy = [g for g in groups if inputs(g[0]["seed"])["mass"] >= 0.2]
            ai = arms.index("follow") if "follow" in arms else arms.index("toe")
            test = [
                max(heavy, key=lambda g: g[ai]["slip_mm"]),
                max(heavy, key=lambda g: g[ai]["tip_mm"]),
            ]
            for pattern in [(0, 1), (1, 0), (1, 1), (0, 0)]:
                matches = [
                    g
                    for g in heavy
                    if (g[0 if ai else -1]["strict"], g[ai]["strict"]) == pattern
                ]
                if matches:
                    test.append(matches[0])
            if batch == "corner-confirm":
                test.append(
                    next(
                        g
                        for g in heavy
                        if g[ai]["strict"] and g[ai]["shape"] == "cylinder"
                    )
                )
            rerun = []
            keys = set()
            for g in test:
                for a in g:
                    k, m, v = a["seed"], a["mode"], a["variant"]
                    name = f"{k}-{m}-{v}"
                    if name in keys:
                        continue
                    keys.add(name)
                    t = []
                    r = single(k, m, "slick", v, t)
                    for key in a:
                        if key != "cpu_ms" and a[key] != r[key]:
                            raise ValueError((name, key, a[key], r[key]))
                    if len(t) != 264 or any(
                        max(f["motor_limits"][0], sum(f["motor_limits"][1:]))
                        > 9.6000001
                        for f in t
                    ):
                        raise ValueError("clock or budget")
                    if v.startswith("follow"):
                        ref = t[14]["target"][1]
                        y = [f["target"][1] for f in t[14:]]
                        if (
                            max(abs(x - ref) for x in y) > 0.00500001
                            or max(abs(x - z) for x, z in zip(y, y[1:])) > 0.00100001
                        ):
                            raise ValueError("lateral")
                    rerun.append(name)
                    dump(
                        dest / (name + ".json"), dict(sha=revision(), result=r, trace=t)
                    )
            results[batch] = dict(
                arms=arms,
                groups=len(groups),
                heavy=len(heavy),
                rerun=rerun,
                worst=[
                    (
                        g[ai]["seed"],
                        g[ai]["mode"],
                        g[ai]["stop"],
                        g[ai]["slip_mm"],
                        g[ai]["tip_mm"],
                    )
                    for g in test[:2]
                ],
                good_and_shallow=sum(
                    g[ai]["strict"] and g[ai]["tip_mm"] <= 0.27 for g in heavy
                ),
                by_shape={
                    shape: dict(
                        n=len(sub),
                        strict=[sum(a["strict"] for a in arm) for arm in zip(*sub)],
                        robust=(
                            sum(all(a["strict"] for a in g[:3]) for g in sub)
                            if batch != "corner-confirm"
                            else None
                        ),
                    )
                    for shape in ("box", "cylinder")
                    for sub in [[g for g in heavy if g[0]["shape"] == shape]]
                },
            )
    finally:
        p.disconnect()
    dump(dest / "audit.json", dict(sha=revision(), results=results))


if __name__ == "__main__":
    run(*sys.argv[1:])
