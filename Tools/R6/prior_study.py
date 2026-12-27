"""Frozen subject-level evaluation for the motion prior. No raw data in reports."""

import sys
from pathlib import Path
from concurrent.futures import ProcessPoolExecutor

import numpy as np

from motion_prior import train, files, Hybrid, TravelIK
from sparse import evaluate
from mask_audit import study
from trial import ROOT, dump, revision


def measure(args):
    folder, stem, model = args
    code, clip = stem.split("_")
    extra = [
        ("travel", lambda c: TravelIK(c, stance=False)),
        ("hybrid", lambda c: Hybrid(c, model)),
    ]
    return stem, evaluate(
        folder, code, clip=clip, include_old=False, landmarks=False, extra=extra
    )


def summary(motions, modes=("travel", "hybrid")):
    result = {}
    for mask in (3, 4, 6):
        rows = [
            [
                next(r for r in m["rows"] if r["mask"] == mask and r["mode"] == mode)
                for mode in modes
            ]
            for m in motions.values()
        ]
        values = np.array([[r["mean_mm"]["world"] for r in pair] for pair in rows])
        delta = values[:, 1] - values[:, 0]
        boots = (
            np.random.default_rng(611).choice(delta, size=(5000, len(delta))).mean(1)
        )
        result[mask] = dict(
            mean_mm=values.mean(0),
            delta_ci95_mm=np.percentile(boots, [2.5, 97.5]),
            subjects=len(rows),
            improved=int((delta < 0).sum()),
            worse=int((delta > 0).sum()),
            within=[int(np.sum(values[:, i] <= 80)) for i in (0, 1)],
            worst_mean_wrist=max(r[1]["mean_mm"]["wrist"] for r in rows),
            peak_drift=max(r[1]["max_drift_mm"] for r in rows),
            flips=sum(r[1]["flips"] for r in rows),
        )
    return result


def run(raw, old, dest):
    raw, old, folder = map(lambda p: Path(p).resolve(), (raw, old, dest))
    if folder.is_relative_to(ROOT):
        raise ValueError("external reports only")
    folder.mkdir(exist_ok=False)
    model, info = train(raw)
    info.update(epochs=model.iterations, loss=model.loss)
    base = dict(sha=revision(), cmd=sys.argv, train=info)
    faults = study(old, factory=lambda cfg: Hybrid(cfg, model))
    if any(x["untrusted_enabled"] for x in faults["rows"]):
        raise ValueError("unexpected control")
    dump(folder / "faults.json", faults)
    with ProcessPoolExecutor(3) as pool:
        for group, src in (("old", old), ("new", raw)):
            clips = ["01_01", "11_01"] if group == "old" else files(src, "new")
            if len({k[:2] for k in clips}) != len(clips):
                raise ValueError("one complete recording per subject required")
            motions = {}
            for stem, result in pool.map(measure, [(src, k, model) for k in clips]):
                if max(r["max_mm"] for r in result["fk"]) > 0.01:
                    raise ValueError("coordinate mismatch " + stem)
                motions[stem] = result
                dump(folder / (stem + ".json"), dict(base, stem=stem, metrics=result))
            report = summary(motions)
            dump(
                folder / (group + ".json"), dict(base, motions=motions, summary=report)
            )
            print(group, report, flush=True)


if __name__ == "__main__":
    run(*sys.argv[1:])
