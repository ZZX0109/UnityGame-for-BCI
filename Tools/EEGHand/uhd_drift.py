"""Secondary online score centering. Preserve every original decision and all primary tests."""
import argparse
import json
from pathlib import Path
import sys

import numpy as np
from scipy.special import softmax

sys.path.insert(0, str(Path(__file__).resolve().parent))
import uhd_decode as core
import uhd_score as score

PRIOR = 5
PLAN = dict(
    analysis="Secondary only. No tuning or selection. No Unity commands.",
    rule="Subtract past mean log probabilities with five flat prior observations. Reset each run.",
    prior=PRIOR, floor=1e-12, models=score.MODELS, primary="selected",
    interpretation="Class bias may reflect drift or earlier finger frequencies. "
                   "This is an unlabelled running correction, not an angle or motion measurement.")


def center(probabilities):
    """Return a corrected stream for ONE run, consulting only previously emitted scores."""
    total = np.zeros(5)
    result = []
    for n, p in enumerate(probabilities):
        p = np.asarray(p, dtype=float)
        if (p.shape != (5,) or not np.isfinite(p).all() or (p < 0).any()
                or (p > 1).any() or abs(p.sum()-1) > 1e-6):
            raise ValueError("Invalid five-class probabilities")
        logp = np.log(np.maximum(PLAN["floor"], p))
        result.append(softmax(logp-total/(PRIOR+n)))
        total += logp
    return np.array(result)


def predict(rows, runs):
    corrected = []
    for run in runs:
        batch = [x for x in rows if x["run"] == run]
        if [x["seq"] for x in batch] != list(range(1, 26)):
            raise ValueError("Incomplete run or wrong ordering")
        output = {m: center(x["probabilities"][m] for x in batch) for m in score.MODELS}
        for i, x in enumerate(batch):
            prediction = {k: x[k] for k in score.CLOCK}
            prediction["probabilities"] = {m: a[i].tolist() for m, a in output.items()}
            prediction["predictions"] = {m: score.FINGERS[a[i].argmax()] for m, a in output.items()}
            score.validate(prediction, runs, True)
            corrected.append(prediction)
    return corrected


def analyze(root, split):
    directory = root/split
    pred = directory/"predictions.jsonl"
    rows, phash = score.read_rows(pred, score.RUNS[split], True)
    alternative = predict(rows, score.RUNS[split])
    refs, rhash = score.read_rows(directory/"reference.jsonl", score.RUNS[split], False)
    for p, r in zip(alternative, refs, strict=True):
        if any(p[k] != r[k] for k in score.CLOCK):
            raise ValueError("Reference clock mismatch")
    y = np.array([score.FINGERS.index(r["cue"]) for r in refs])

    def decisions(trials):
        return np.array([[score.FINGERS.index(t["predictions"][m]) for t in trials] for m in score.MODELS])

    original, adjusted = decisions(rows), decisions(alternative)
    null = score.randomization(y, adjusted)
    methods, comparisons = {}, {}
    for m, before, after, chance in zip(score.MODELS, original, adjusted, null, strict=True):
        methods[m] = dict(score.counts(y, after), **chance)
        comparisons[m] = dict(score.paired(y == after, y == before), changed=int((after != before).sum()),
                              original=score.counts(y, before))
    score.adjust(methods, "permutation_p_greater")
    score.adjust(comparisons, "p_two_sided")
    return dict(split=split, predictions_sha256=phash, reference_sha256=rhash, corrected=alternative,
                methods=methods, corrected_vs_original=comparisons)


def identity(root):
    code = {p.name: core.digest(p) for p in (Path(__file__), Path(score.__file__), Path(core.__file__))}
    return dict(plan=dict(PLAN, models=list(score.MODELS)), code=code,
                model_lock=core.digest(root/"spatial.lock"), validation=core.digest(root/"validation/drift.json"))


def run(root, stage):
    lock = root/"drift.lock"
    if stage == "pilot":
        split = "pilot"
    elif stage == "lock":
        core.check(not (root/"test").exists() and not lock.exists(), "Already opened or locked")
        split = "validation"
    else:
        core.check(json.loads(lock.read_bytes()) == identity(root), "Changed drift analysis")
        split = "test"
    study = analyze(root, split)
    core.save(root/split/"drift.json", study)
    if stage == "lock":
        core.save(lock, identity(root))
    print(split, {k: (v["original"]["correct"], study["methods"][k]["correct"])
                  for k, v in study["corrected_vs_original"].items()})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=("pilot", "lock", "evaluate"))
    parser.add_argument("--root", required=True, type=Path)
    args = parser.parse_args()
    run(args.root, args.stage)
