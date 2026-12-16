"""Read-only audit of two frozen ds008446 evaluations. No classifier is refitted.

python Tools/EEGHand/finger_spatial_check.py --data ../EEG-Data/FingerMI --root ../EEG-Evidence/M3c/Scalp
--group 1 or --group 2 checks a single cohort without writing a file. The default
combines both only after verification and exclusively creates root/combined.json.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import sys

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import finger_spatial as spatial
from finger_mi_extra_fetch import targets
from finger_mi_fetch import SHA256 as FIRST
from finger_mi_replication_fetch import SHA256 as SECOND


DEV = tuple(f"sub-{i:02}" for i in range(1, 5))
GROUPS = {i: tuple(f"sub-{j:02}" for j in range(4*i+1, 4*i+5)) for i in (1, 2)}
DIGITS = ("thumb", "index", "middle", "ring", "little")
BANDS, BROAD, SELECTED = "relative_bands", "broadband", "fusion"
COMPONENTS = ("power", "spatial", "spatial_split", "slow")
CANDIDATES = (BANDS, *COMPONENTS, "ensemble", "central_evoked", SELECTED)
SINGLE = (BROAD, BANDS, *COMPONENTS, "central_evoked", "posterior_evoked", "precue")
METHODS = (*SINGLE, "ensemble", SELECTED)
CODE = ("finger_spatial.py", "finger_mi.py", "finger_mi_check.py", "finger_mi_replication.py")
FROZEN = ("protocol.json", "models.json", "development.json")
DRAWS = 99_999
SEED = 8446


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def equal(actual, expected, where):
    if isinstance(expected, dict):
        require(isinstance(actual, dict) and set(actual) == set(expected), where + " fields")
        for k, item in expected.items():
            equal(actual[k], item, f"{where}/{k}")
    elif isinstance(expected, list):
        require(isinstance(actual, list) and len(actual) == len(expected), where + " length")
        for i, item in enumerate(expected):
            equal(actual[i], item, f"{where}/{i}")
    elif isinstance(expected, float):
        require(type(actual) in (int, float) and math.isclose(actual, expected, abs_tol=1e-12, rel_tol=1e-11),
                where + " mismatch")
    else:
        require(type(actual) is type(expected) and actual == expected, where + " mismatch")


def validate_files(data, hashes, pinned, seen):
    require(hashes == pinned, "Wrong subject, run or source hash in manifest")
    for key, sha in pinned.items():
        require(digest(data/key) == sha, f"Modified input {key}")
        if key.endswith(".edf"):
            require(sha not in seen, "Repeated EDF")
            seen.add(sha)


def frozen(data, directory, subjects):
    lock = load(directory/"lock.json")
    require(lock["code"] == {name: digest(Path(__file__).with_name(name)) for name in CODE},
            "Source code differs from experiment lock")
    require(lock["files"] == {name: digest(directory/name) for name in FROZEN}, "Changed frozen files")
    protocol = load(directory/"protocol.json")
    models = load(directory/"models.json")
    dev = load(directory/"development.json")
    scores = load(directory/"test"/"scores.json")
    require(scores["lock"] == digest(directory/"lock.json"), "Wrong test lock")
    require(tuple(protocol["selection_people"]) == DEV and tuple(protocol["evaluation_people"]) == subjects
            and tuple(scores["subjects"]) == subjects and tuple(models["models"]) == subjects
            and not models["excluded"] and protocol["split"] == "Within each new person R01 1-60 -> all R02",
            "Unexpected subjects, split or exclusions")
    require(tuple(protocol["candidates"]) == CANDIDATES and tuple(dev["correct"]) == DEV,
            "Development roster or candidate mismatch")
    totals = {m: sum(dev["correct"][s][m] for s in DEV) for m in METHODS}
    require(totals == dev["totals"] and max(CANDIDATES, key=totals.get) == dev["selected"] == SELECTED,
            "Frozen development choice mismatch")
    seen = set()
    validate_files(data, dev["sources"], {k: v for k, v in (FIRST | SECOND).items() if k.startswith("sub-")}, seen)
    for test, files in ((False, models["sources"]), (True, scores["files"])):
        pins = {k: v for k, v in targets(test, subjects).items() if k.startswith("sub-")}
        validate_files(data, files, pins, seen)
    return models, scores


def probabilities(models, train, test):
    """Reuse only the locked raw feature extraction. Independently evaluate every logit and mixture."""
    require(set(models) == set(train) == set(test) == set(SINGLE), "Unexpected feature bank")
    output = {}
    for name, pars in models.items():
        x, z = train[name][:60], test[name]
        mean, scale = np.asarray(pars["mean"]), np.asarray(pars["scale"])
        require(len(x) == 60 and np.allclose(x.mean(axis=0), mean, atol=1e-10, rtol=1e-10)
                and np.all(scale > 0) and np.allclose(np.where(x.std(0) == 0, 1., x.std(0)), scale,
                                                   atol=1e-10, rtol=1e-10), "R01 scaler mismatch: " + name)
        logits = ((z-mean)/scale) @ np.asarray(pars["weights"]).T + pars["bias"]
        values = np.exp(logits-logits.max(axis=1, keepdims=True))
        output[name] = values / values.sum(axis=1, keepdims=True)
    output["ensemble"] = sum(output[k] for k in COMPONENTS)/4
    output[SELECTED] = .5 * (output[BANDS] + output["central_evoked"])
    return output


def check_row(prediction, reference, subject, seq, label, probabilities):
    start = (16 + (seq-1)*12)*512
    key = dict(subject=subject, run=2, seq=seq, trial_id=f"{subject}-R02-{seq:03}", hand=None,
               cue_sample=start, stop_sample_exclusive=start+5*512)
    equal(reference, dict(key, cue=DIGITS[label]), "reference")
    require(set(prediction) == set(key) | {"probabilities"}, "Prediction has unexpected fields")
    equal({k: prediction[k] for k in key}, key, "prediction")
    bank = prediction["probabilities"]
    require(set(bank) == set(METHODS), "Wrong model list")
    choices = {}
    for name, vector in bank.items():
        require(isinstance(vector, list) and len(vector) == 5
                and all(type(p) in (int, float) and 0 <= p <= 1 for p in vector)
                and math.isclose(sum(vector), 1., rel_tol=0, abs_tol=1e-12)
                and np.allclose(vector, probabilities[name][seq-1], rtol=1e-10, atol=1e-12)
                and np.argmax(vector) == np.argmax(probabilities[name][seq-1]),
                f"Probability mismatch: {subject} {seq} {name}")
        choices[name] = int(np.argmax(vector))
    return choices


def compare(truth, baseline, selected, draws=DRAWS):
    """Paired exact two-sided McNemar and percentile CI with paired person-specific block draws."""
    require(truth.shape == baseline.shape == selected.shape and truth.ndim == 2
            and truth.shape[1] % 5 == 0, "Unaligned trials")
    a, b = truth == baseline, truth == selected
    lost = int(np.count_nonzero(a & ~b))
    won = int(np.count_nonzero(~a & b))
    n = lost + won
    tail = sum(math.comb(n, k) for k in range(min(lost, won)+1))
    p = min(1., 2*tail / 2**n)
    paired = dict(both_correct=int((a & b).sum()), both_wrong=int((~a & ~b).sum()),
                  baseline_only=lost, candidate_only=won, p_exact_two_sided=p)
    rng = np.random.default_rng(SEED)
    bootstrap = np.zeros(draws)
    for subject in (b.astype(int) - a.astype(int)):
        blocks = subject.reshape(-1, 5).sum(1)
        indices = rng.integers(len(blocks), size=(draws, len(blocks)))
        bootstrap += blocks[indices].sum(axis=1)
    return dict(paired=paired, difference=dict(delta=(won-lost)/truth.size,
                block_bootstrap_95=np.percentile(bootstrap/truth.size, [2.5, 97.5]).tolist()))


def summarize(subjects, truth, choices, draws=DRAWS):
    require(len(set(subjects)) == len(subjects) and truth.shape == (len(subjects), 75)
            and set(choices) == set(METHODS) and all(x.shape == truth.shape for x in choices.values()),
            "Unexpected trial matrix")
    blocks = truth.reshape(len(subjects), 15, 5)
    require(np.all(np.sort(blocks, axis=-1) == np.arange(5)), "Unbalanced five-cue block")
    correct = {k: (truth == v).sum(axis=1) for k, v in choices.items()}
    rng = np.random.default_rng(SEED)
    counts = {m: 0 for m in METHODS}
    for start in range(0, draws, 1000):
        samples = rng.permuted(np.broadcast_to(blocks, (min(draws-start, 1000), *blocks.shape)), axis=-1)
        for m in METHODS:
            matches = (samples == choices[m].reshape(blocks.shape)).sum(axis=(1, 2, 3))
            counts[m] += int((matches >= correct[m].sum()).sum())
    methods = {}
    for m in METHODS:
        cm = np.zeros((5, 5), dtype=int)
        np.add.at(cm, (truth, choices[m]), 1)
        methods[m] = dict(correct=int(cm.trace()), n=truth.size, accuracy=float(cm.trace()/truth.size),
                          null_at_least_observed=counts[m], p_greater=(counts[m]+1)/(draws+1),
                          confusion=cm.tolist(), hits_per_subject=correct[m].tolist(),
                          recall=dict(zip(DIGITS, (cm.diagonal()/cm.sum(axis=1)).tolist())))
    return dict(subjects=list(subjects), selected=SELECTED, baseline=BANDS, methods=methods,
                comparisons={m: compare(truth, choices[m], choices[SELECTED], draws) for m in (BANDS, BROAD)})


def check_group(data, directory, group):
    subjects = GROUPS[group]
    models, scores = frozen(data, directory, subjects)
    test = directory/"test"
    def read(name):
        rows = [json.loads(s) for s in (test/name).read_text(encoding="utf-8").splitlines()]
        require(len(rows) == len(subjects)*75, "Missing or extra R02 trials")
        return rows

    predicted, reference = read("predictions.jsonl"), read("reference.jsonl")
    truth = np.empty((len(subjects), 75), dtype=int)
    outputs = {m: np.empty_like(truth) for m in METHODS}
    for i, sub in enumerate(subjects):
        train, _, _, _ = spatial.read(data, sub, 1)
        x, labels, onsets, _ = spatial.read(data, sub, 2)
        require(np.array_equal(onsets, np.arange(16, 916, 12)*512), "Trigger schedule mismatch")
        bank = probabilities(models["models"][sub], train, x)
        truth[i] = labels
        for j, label in enumerate(labels):
            k = i*75+j
            for name, value in check_row(predicted[k], reference[k], sub, j+1, label, bank).items():
                outputs[name][i, j] = value
    result = summarize(subjects, truth, outputs)
    for key in ("methods", "baseline", "selected", "subjects"):
        equal(scores[key], result[key], key)
    for key, value in result["comparisons"][BANDS].items():
        equal(scores[key], value, key)
    result["hashes"] = {f: digest(directory/f) for f in
                        ("lock.json", *FROZEN, "test/scores.json", "test/predictions.jsonl", "test/reference.jsonl")}
    result["edf"] = [v for k, v in (models["sources"] | scores["files"]).items() if k.endswith(".edf")]
    print(directory.name, {m: v["correct"] for m, v in result["methods"].items()})
    return result, truth, outputs


def combine(data, root):
    checked = [check_group(data, root/f"group{i}", i) for i in (1, 2)]
    first, second = (item[0] for item in checked)
    require(first["hashes"]["development.json"] == second["hashes"]["development.json"]
            and len(set(first["edf"] + second["edf"])) == 16, "Overlapping EEG or inconsistent selection")
    truth = np.vstack([item[1] for item in checked])
    choices = {m: np.vstack([item[2][m] for item in checked]) for m in METHODS}
    report = summarize(GROUPS[1]+GROUPS[2], truth, choices)
    report.update(groups=dict(group1=first, group2=second), draws=DRAWS, seed=SEED,
                  classes=DIGITS, script=digest(Path(__file__)),
                  checks="Verified locks, source SHA-256, raw labels, R01 scaler statistics, all R02 "
                         "model probabilities, mixtures and scores. Reused frozen raw feature extraction.",
                  statistics="Fixed people. Resampled paired five-cue blocks within each person. "
                             "Two-sided exact McNemar. One-sided chance test permutes labels within each block.",
                  limits="Cue classification, hand unknown. No glove. Only fusion vs relative_bands was primary. "
                         "A paired difference alone cannot establish above-chance decoding. No correction for "
                         "multiple exploratory comparisons. Trial-level dependence limits inference.")
    with (root/"combined.json").open("x", encoding="utf-8") as stream:
        json.dump(report, stream, indent=2, allow_nan=False)
        stream.write("\n")
    print("combined", {m: v["correct"] for m, v in report["methods"].items()}, report["comparisons"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--group", type=int, choices=(1, 2))
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        if args.group:
            check_group(args.data/"ds008446", args.root/f"group{args.group}", args.group)
        else:
            combine(args.data/"ds008446", args.root)
