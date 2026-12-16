"""Training-only sensitivity analysis for Lee S2. Use R07 as a development check only."""
import argparse
import json
from pathlib import Path
import sys

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import uhd_filterbank as bank
import uhd_drift as drift
import uhd_score as score
from uhd_decode import check, digest, save


def choose(folds):
    check(len(folds) == len(bank.TRAIN), "Need all six training folds")
    totals = {k: [sum(row[k][t] for row in folds) for t in ("raw", "centered")]
              for k in (*bank.CANDIDATES, "precue")}
    return max(bank.CANDIDATES, key=lambda k: totals[k][1]), totals


def diagnostic(x, c, y):
    check(len(y) == 25*len(bank.TRAIN), "Incomplete training data")
    folds = []
    for run in bank.TRAIN:
        mask = np.arange(len(y))//25 == run-1
        params = bank.fit(bank.subset(x, ~mask), c[~mask], y[~mask])
        probs = bank.infer(params, bank.subset(x, mask), c[mask])
        folds.append({k: dict(raw=int((probs[k].argmax(axis=1) == y[mask]).sum()),
                              centered=int((drift.center(probs[k]).argmax(axis=1) == y[mask]).sum()))
                      for k in (*bank.CANDIDATES, "precue")})
    selected, totals = choose(folds)
    return dict(analysis="Exploratory leave-run-out on training only. Does not replace the selected classifier.",
                run_hits=folds, total_original_and_centered=totals, selected=selected)


def identity(path):
    files = (Path(__file__), Path(bank.__file__), Path(drift.__file__), Path(bank.core.__file__),
             Path(score.__file__))
    return dict(model=digest(path), code={p.name: digest(p) for p in files})


def lock(data, root):
    x, c, y, _, sources = bank.collect(data, bank.TRAIN)
    stats = diagnostic(x, c, y)
    path = root/"training/model.json"
    save(path, dict(stats, sources=sources, test=[bank.VAL[0]], params=bank.fit(x, c, y)))
    save(path.with_suffix(".lock"), identity(path))
    print(stats["selected"], stats["total_original_and_centered"])


def validate(data, root):
    path = root/"training/model.json"
    check(identity(path) == json.loads(path.with_suffix(".lock").read_bytes()), "Development model changed")
    state = json.loads(path.read_bytes())
    check(all(digest(data/k) == v for k, v in state["sources"].items()), "Changed development files")
    run = bank.VAL[0]
    x, c, truth, times, src = bank.collect(data, (run,))
    check(not set(src.values()) & set(state["sources"].values()), "Repeated validation data")
    raw = bank.infer(state["params"], x, c)
    corrected = drift.center(raw[state["selected"]])
    results = dict(broadband=raw["broadband"], precue=raw["precue"],
                   raw=raw[state["selected"]], centered=corrected)
    guesses = {k: v.argmax(axis=1) for k, v in results.items()}
    output = dict(run=run, use="Development only. Not a final test.", sources=src,
                  selected=state["selected"], metrics={k: score.counts(truth, v) for k, v in guesses.items()},
                  paired=score.paired(guesses["centered"] == truth, guesses["raw"] == truth),
                  predictions=[dict(t, probabilities={k: p[i].tolist() for k, p in results.items()})
                               for i, t in enumerate(times)])
    save(root/"training/development-R07.json", output)
    bank.core.write(root/"development", times, results, "centered", truth)
    save(root/"development/sources.json", dict(sources=src, model_lock=digest(path.with_suffix(".lock")),
                                              selected=state["selected"], online_centered=True))
    print({k: v["correct"] for k, v in output["metrics"].items()})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=("lock", "validate"))
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--data", type=Path, required=True)
    opts = parser.parse_args()
    with threadpool_limits(limits=1):
        (lock if opts.stage == "lock" else validate)(opts.data, opts.root)
