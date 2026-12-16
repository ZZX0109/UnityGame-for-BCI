"""Independent, fixed spatial-covariance replication in the final ds008446 participants."""
import argparse
import json
from pathlib import Path
import sys

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import finger_spatial as fs
import finger_spatial_check as review
from finger_mi import check, digest, load, save

GROUPS = {3: fs.NEW[8:12], 4: fs.NEW[12:]}
SELECTED = "spatial"
COMPARATORS = ("broadband", "fusion", "relative_bands", "precue")
PROTOCOL = dict(selection="Sub-05..12 are exploratory. Their best of eleven was spatial. "
                "Confirm unchanged classifier on sub-13..20 only. Exclude only incomplete R01.",
                primary=SELECTED, comparator="broadband", diagnostics=list(COMPARATORS[1:]),
                split="First 60 random R01 trials per person, no refit. All random R02 trials.",
                labels="Prompt, five digits. Unknown hand. No glove. Do not actuate.",
                code="Center 21 FC/C/CP EEG channels, causal 8-13, 13-20, 20-30 Hz filters. "
                     "Trace-normalized 5% shrunk log-covariance for [1,5) s then L2 logistic regression.",
                tests="One-sided within-block permutation vs chance, exact paired McNemar vs broadband. "
                      "Conditional block bootstrap. Other comparisons are descriptive.")


def identity(root):
    previous = load(root/"combined.json")
    check(previous["subjects"] == list(fs.NEW[:8]) and previous["methods"][SELECTED]["correct"] == 140,
          "Different exploratory cohort")
    return dict(code=fs.code_hashes() | {p.name: digest(p) for p in (Path(__file__), Path(review.__file__))},
                exploratory=digest(root/"combined.json"))


def freeze(data, root, group):
    folder = root/"confirmation"
    protocol = folder/"protocol.json"
    plan = dict(PROTOCOL, subjects=list(fs.NEW[8:]), hashes=identity(root))
    if protocol.exists():
        check(plan == load(protocol), "Changed replication plan")
    else:
        save(protocol, plan)
    dest = folder/f"batch{group}.json"
    check(not dest.exists() and not (folder/"scores.json").exists(), "Already fitted or evaluated")
    subjects = GROUPS[group]
    fs.verify_inputs(data, subjects, False)
    excluded, models, src = {}, {}, {}
    for subject in subjects:
        paths = fs.paths(data, subject, 1)
        if paths["eeg.edf"].stat().st_size != 60985856:
            excluded[subject] = dict(reason="Incomplete R01", bytes=paths["eeg.edf"].stat().st_size)
            src.update({p.relative_to(data).as_posix(): digest(p) for p in paths.values()})
            continue
        x, y, _, hashes = fs.read(data, subject, 1)
        src.update(hashes)
        models[subject] = fs.train(x, y)
    check(models, "No complete R01 recordings")
    save(dest, dict(models=models, sources=src, excluded=excluded))
    save(dest.with_suffix(".lock"), dict(protocol=digest(protocol), model=digest(dest)))
    print("Frozen", group, list(models), "excluded", excluded)


def summary(subjects, y, predictions, draws=fs.audit.DRAWS):
    check(len(subjects) == len(set(subjects)) == len(y) and y.shape[1] == 75, "Invalid cohort")
    check(set(predictions) == {SELECTED, *COMPARATORS}, "Unexpected analyses")
    chance = fs.audit.permutation(y, predictions, draws)
    for key, pred in predictions.items():
        cm = np.bincount((5*y + pred).ravel(), minlength=25).reshape(5, 5)
        chance[key].update(hits_per_subject=(pred == y).sum(axis=1).tolist(), confusion=cm.tolist(),
                           recall=dict(zip(fs.mi.DIGITS, (cm.diagonal()/cm.sum(axis=1)).tolist())))
    return dict(subjects=subjects, selected=SELECTED, methods=chance, draws=draws,
                comparisons={k: review.compare(y, predictions[k], predictions[SELECTED], draws)
                             for k in COMPARATORS})


def evaluate(data, root):
    folder = root/"confirmation"
    protocol = folder/"protocol.json"
    check(not (folder/"scores.json").exists() and load(protocol) == dict(
          PROTOCOL, subjects=list(fs.NEW[8:]), hashes=identity(root)), "Invalid or already used plan")
    subjects, excluded, seen, models = [], {}, set(), {}
    for number in (1, 2):
        previous = root/f"group{number}"
        files = (load(previous/"development.json")["sources"] | load(previous/"models.json")["sources"]
                 | load(previous/"test/scores.json")["files"])
        seen.update(h for name, h in files.items() if name.endswith(".edf"))
    for group, ids in GROUPS.items():
        path = folder/f"batch{group}.json"
        check(load(path.with_suffix(".lock")) == dict(protocol=digest(protocol), model=digest(path)),
              "Changed models")
        frozen = load(path)
        check(set(frozen["models"]) | set(frozen["excluded"]) == set(ids), "Missing participant")
        pins = {k: h for k, h in fs.targets(False, ids).items() if k.startswith("sub-")}
        review.validate_files(data, frozen["sources"], pins, seen)
        subjects.extend(frozen["models"])
        models.update(frozen["models"])
        excluded.update(frozen["excluded"])
    fs.verify_inputs(data, subjects, True)
    pred, refs, labels, sources = [], [], [], {}
    choices = {k: [] for k in (SELECTED, *COMPARATORS)}
    for subject in subjects:
        train, _, _, _ = fs.read(data, subject, 1)
        x, y, times, hashes = fs.read(data, subject, 2)
        study = fs.infer(models[subject], x)
        manual = review.probabilities(models[subject], train, x)
        for k in choices:
            np.testing.assert_allclose(manual[k], study[k], rtol=0, atol=1e-10)
            choices[k].append(study[k].argmax(axis=1))
        sha = next(h for name, h in hashes.items() if name.endswith(".edf"))
        check(sha not in seen, "Repeated EEG")
        seen.add(sha)
        sources.update(hashes)
        labels.append(y)
        for i, t in enumerate(times):
            key = dict(subject=subject, run=2, trial_id=f"{subject}-R02-{i+1:03}",
                       cue_sample=int(t), stop_sample_exclusive=int(t)+5*fs.FS, hand=None)
            pred.append(dict(key, probabilities={k: study[k][i].tolist() for k in choices}))
            refs.append(dict(key, cue=fs.mi.DIGITS[y[i]]))
    result = summary(subjects, np.stack(labels), {k: np.stack(v) for k, v in choices.items()})
    for name, rows in (("predictions", pred), ("reference", refs)):
        with (folder/(name+".jsonl")).open("x", encoding="utf8") as stream:
            stream.writelines(json.dumps(r, allow_nan=False)+"\n" for r in rows)
    save(folder/"scores.json", dict(result, excluded=excluded, sources=sources, protocol=digest(protocol)))
    print("Hits", {k: v["correct"] for k, v in result["methods"].items()}, result["comparisons"]["broadband"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=("lock", "evaluate"))
    parser.add_argument("--group", type=int, choices=tuple(GROUPS))
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--data", type=Path, required=True)
    args = parser.parse_args()
    if (args.stage == "lock") != (args.group is not None):
        parser.error("Use --group with lock only")
    with threadpool_limits(limits=1):
        if args.stage == "lock":
            freeze(args.data/"ds008446", args.root, args.group)
        else:
            evaluate(args.data/"ds008446", args.root)
