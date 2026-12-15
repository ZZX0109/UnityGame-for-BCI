"""Offline Lee S2 cue classification. Accept only one complete validation or test split."""
import argparse
from collections import Counter
import csv
import hashlib
import json
import math
from pathlib import Path

import numpy as np
from scipy.stats import binomtest


FINGERS = ("thumb", "index", "middle", "ring", "little")
MODELS = ("broadband", "selected", "precue")
RUNS = {"pilot": (2,), "development": (7,), "validation": (7, 8), "test": (9, 10)}
CLOCK = ("subject", "run", "seq", "trial_id", "cue_sample", "stop_sample_exclusive")
PRED = set(CLOCK) | {"predictions", "probabilities"}
REF = set(CLOCK) | {"cue"}
ERROR_FIELDS = (*CLOCK, "model", "cue", "prediction", "probability", "cue_probability")
HZ = 600
DRAWS = 100_000
SEED = 20261215


def unique_object(pairs):
    obj = {}
    for name, value in pairs:
        if name in obj:
            raise ValueError(f"Duplicate field {name!r}")
        obj[name] = value
    return obj


def validate(row, runs, prediction):
    expected = PRED if prediction else REF
    if type(row) is not dict or row.keys() != expected:
        raise ValueError(f"Expected exactly {sorted(expected)}")
    numbers = ("run", "seq", "cue_sample", "stop_sample_exclusive")
    if not all(type(row[key]) is int for key in numbers):
        raise ValueError("Run, sequence and sample indices must be integers")
    run, seq = row["run"], row["seq"]
    if (row["subject"] != "S2" or run not in runs or not 1 <= seq <= 25
            or row["trial_id"] != f"S2-R{run:02}-{seq:03}"):
        raise ValueError("Invalid S2 run or trial identity")
    if row["cue_sample"] < 0 or row["stop_sample_exclusive"] != row["cue_sample"] + 3*HZ:
        raise ValueError("Expected the half-open 1800-sample cue window")
    if not prediction:
        if row["cue"] not in FINGERS:
            raise ValueError("Unknown cue")
        return
    for key in ("predictions", "probabilities"):
        if type(row[key]) is not dict or row[key].keys() != set(MODELS):
            raise ValueError(f"Unexpected {key} fields")
    for model in MODELS:
        p = row["probabilities"][model]
        if (type(p) is not list or len(p) != len(FINGERS)
                or not all(type(v) is float and math.isfinite(v) and 0 <= v <= 1 for v in p)
                or abs(math.fsum(p)-1) > 1e-6):
            raise ValueError(f"Invalid probability vector for {model}")
        if row["predictions"][model] != FINGERS[p.index(max(p))]:
            raise ValueError(f"Prediction differs from first argmax for {model}")


def read_rows(path, runs, prediction):
    raw = path.read_bytes()
    rows = {}
    for i, line in enumerate(raw.decode("utf-8-sig").splitlines(), 1):
        try:
            row = json.loads(line, object_pairs_hook=unique_object)
            validate(row, runs, prediction)
        except ValueError as error:
            raise ValueError(f"{path.name} line {i}: {error}") from error
        key = row["run"], row["seq"]
        if key in rows:
            raise ValueError(f"{path.name} duplicate trial {key}")
        rows[key] = row
    for run in runs:
        ordered = [rows[run, i] for i in range(1, 26) if (run, i) in rows]
        if len(ordered) != 25:
            raise ValueError(f"{path.name} incomplete R{run:02}")
        if any(b["cue_sample"] < a["stop_sample_exclusive"] for a, b in zip(ordered, ordered[1:])):
            raise ValueError(f"{path.name} nonchronological or overlapping trials")
        if not prediction and Counter(r["cue"] for r in ordered) != {f: 5 for f in FINGERS}:
            raise ValueError(f"{path.name} R{run:02} must contain five cues per finger")
    return [rows[k] for k in sorted(rows)], hashlib.sha256(raw).hexdigest()


def counts(truth, guesses):
    """Rows are cue classes and columns are predictions, both in FINGERS order."""
    matrix = np.bincount(5*truth+guesses, minlength=25).reshape(5, 5)
    recall = matrix.diagonal()/matrix.sum(axis=1)
    correct, n = int(matrix.trace()), truth.size
    return dict(n=n, correct=correct, errors=n-correct, accuracy=correct/n,
                balanced_accuracy=float(recall.mean()), confusion=matrix.tolist(),
                recall=dict(zip(FINGERS, recall.tolist())),
                support=dict(zip(FINGERS, matrix.sum(axis=1).tolist())),
                predicted_counts=dict(zip(FINGERS, matrix.sum(axis=0).tolist())))


def paired(a, b):
    """Exact two-sided McNemar test on paired trial correctness indicators."""
    wins = int(np.sum(a & ~b))
    losses = int(np.sum(~a & b))
    discordant = wins+losses
    p = float(binomtest(wins, discordant, p=.5).pvalue) if discordant else 1.
    return dict(first_only=wins, second_only=losses, both_correct=int(np.sum(a & b)),
                both_wrong=int(np.sum(~a & ~b)), accuracy_difference=(wins-losses)/a.size,
                p_two_sided=p)


def randomization(truth, guesses, draws=DRAWS):
    """Permute 25 cue labels separately in each run, using the same draw for all models."""
    generator = np.random.Generator(np.random.PCG64(SEED))
    observed = np.sum(guesses == truth, axis=1)
    expected = truth.size // len(FINGERS)
    greater = np.zeros(len(guesses), dtype=np.int64)
    two = np.zeros_like(greater)
    for start in range(0, draws, 1000):
        size = min(draws-start, 1000)
        block = np.broadcast_to(truth.reshape(-1, 25), (size, truth.size // 25, 25))
        permuted = generator.permuted(block, axis=2).reshape(size, 1, truth.size)
        hits = np.sum(permuted == guesses, axis=2)
        greater += np.sum(hits >= observed, axis=0)
        two += np.sum(abs(hits-expected) >= abs(observed-expected), axis=0)
    return [dict(permutation_p_two_sided=(int(t)+1)/(draws+1),
                 permutation_p_greater=(int(g)+1)/(draws+1),
                 permutation_extreme_two_sided=int(t), permutation_extreme_greater=int(g))
            for t, g in zip(two, greater, strict=True)]


def adjust(rows, key):
    """Holm correction across the three models or the three paired comparisons."""
    previous = 0.
    for i, record in enumerate(sorted(rows.values(), key=lambda x: x[key])):
        previous = min(1., max(previous, (len(rows)-i)*record[key]))
        record[key+"_holm"] = previous


def evaluate(root, split):
    if split not in RUNS:
        raise ValueError("Choose pilot, development, validation or test")
    directory = Path(root) / split
    runs = RUNS[split]
    pred, phash = read_rows(directory/"predictions.jsonl", runs, True)
    ref, rhash = read_rows(directory/"reference.jsonl", runs, False)
    errors = []
    for p, r in zip(pred, ref, strict=True):
        if any(p[key] != r[key] for key in CLOCK):
            raise ValueError(f"Trial or sample mismatch {r['trial_id']}")
        for model, answer in p["predictions"].items():
            if answer == r["cue"]:
                continue
            probs = p["probabilities"][model]
            errors.append(dict(r, model=model, prediction=answer,
                               probability=probs[FINGERS.index(answer)],
                               cue_probability=probs[FINGERS.index(r["cue"])]))
    truth = np.array([FINGERS.index(r["cue"]) for r in ref])
    guesses = np.array([[FINGERS.index(p["predictions"][m]) for p in pred] for m in MODELS])
    randomized = randomization(truth, guesses)
    metrics, success = {}, {}
    for model, answer, stats in zip(MODELS, guesses, randomized, strict=True):
        success[model] = truth == answer
        row = counts(truth, answer)
        row.update(stats)
        by_run = {}
        for i, run in enumerate(runs):
            section = slice(i*25, (i+1)*25)
            by_run[str(run)] = counts(truth[section], answer[section])
        row["runs"] = by_run
        metrics[model] = row
    comparisons = {f"{a}_vs_{b}": paired(success[a], success[b])
                   for a, b in (("selected", "broadband"), ("selected", "precue"),
                                ("broadband", "precue"))}
    adjust(metrics, "permutation_p_two_sided")
    adjust(metrics, "permutation_p_greater")
    adjust(comparisons, "p_two_sided")
    result = dict(subject="S2", split=split, runs=list(runs), n=len(truth), chance=.2,
                  fs_hz=HZ, cue_window_samples=3*HZ, fingers=list(FINGERS), models=metrics,
                  input_sha256={"predictions.jsonl": phash, "reference.jsonl": rhash},
                  confusion_axes="Rows are cue labels and columns are predictions in fingers order.",
                  paired=comparisons, paired_method="Exact two-sided McNemar on discordant trials.",
                  permutation=dict(
                      seed=SEED, draws=DRAWS, generator="PCG64",
                      procedure="Randomly permute labels independently within each run, preserving "
                      "five of each class. Accuracy equals balanced accuracy by design. "
                      "Compare absolute deviations from 20% correct for two-sided tests. "
                      "The upper tail tests above-chance performance. Include ties and use the "
                      "plus-one correction. Holm corrections are separate per set of three tests."),
                  limitations=[
                      "One participant with five trials per class per run. Samples within a "
                      "run may be dependent. Permutation requires within-run exchangeability.",
                      "Validation results used to choose a model are exploratory.",
                      "Precue is a negative control. Schema checks cannot establish causal training.",
                      "Cue labels describe instructed movements. No glove trajectory is scored."])
    return result, errors


def score(root, split):
    result, errors = evaluate(root, split)
    directory = Path(root)/split
    payload = json.dumps(result, ensure_ascii=False, allow_nan=False, indent=2)+"\n"
    with (directory/"errors.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=ERROR_FIELDS)
        writer.writeheader()
        writer.writerows(errors)
    (directory/"scores.json").write_text(payload, encoding="utf-8")
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", required=True, type=Path)
    parser.add_argument("--split", required=True, choices=RUNS)
    args = parser.parse_args()
    result = score(args.root, args.split)
    for name, row in result["models"].items():
        print(name, f"{row['correct']}/{row['n']}", f"BA={row['balanced_accuracy']:.3f}",
              f"two-sided permutation p={row['permutation_p_two_sided']:.6g}")


if __name__ == "__main__":
    main()
