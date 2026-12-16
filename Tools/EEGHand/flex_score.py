"""Score the Miller fingerflex ECoG benchmark from held-out JSONL exports only."""
import argparse
from pathlib import Path
from statistics import correlation, fmean
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from grip_score import FINGERS, unit
from score import jsonl, number, read_object, write_json


SLOTS = 16
STEP = 125  # Samples at 1 kHz.
TEST = range(121, 151)
CLASSIFIERS = ("predicted", "base_predicted")
LABELS = ("cue", *CLASSIFIERS)
FIELDS = {"trial", "slot", *LABELS, "stop", "ref", "raw", "copy"}


def validate(row, where):
    if row.keys() != FIELDS:
        raise ValueError(f"{where}: missing or unexpected fields {row.keys() ^ FIELDS}")
    if (any(type(row[k]) is not int for k in ("trial", "slot", "stop", *LABELS))
            or row["trial"] not in TEST or not 0 <= row["slot"] < SLOTS or row["stop"] < STEP
            or any(not 1 <= row[k] <= 5 for k in LABELS)):
        raise ValueError(f"{where}: invalid trial, slot, stop, cue or predicted class")
    if (not isinstance(row["ref"], list) or len(row["ref"]) != 5
            or any(v is not None and not unit(v) for v in row["ref"])):
        raise ValueError(f"{where}: expected five normalized or missing references")
    if (not isinstance(row["raw"], list) or len(row["raw"]) != 5
            or not all(number(v) for v in row["raw"]) or not number(row["copy"])):
        raise ValueError(f"{where}: expected five finite estimates and a finite copy baseline")


def load(path, hashes):
    trials = []
    for index, (where, row) in enumerate(jsonl(path, hashes)):
        validate(row, where)
        offset, slot = divmod(index, SLOTS)
        if row["trial"] != TEST.start + offset or row["slot"] != slot:
            raise ValueError(f"{where}: duplicate, missing or unordered trial/slot")
        if slot == 0:
            if trials and row["stop"] - STEP < trials[-1][-1]["stop"]:
                raise ValueError(f"{where}: overlapping or reversed trial")
            trials.append([])
        trial = trials[-1]
        if trial and row["stop"] - trial[-1]["stop"] != STEP:
            raise ValueError(f"{where}: stop samples must advance by {STEP} within a trial")
        if trial and any(row[k] != trial[0][k] for k in LABELS):
            raise ValueError(f"{where}: class changed within trial")
        trial.append(row)
    if len(trials) != len(TEST) or len(trials[-1]) != SLOTS:
        raise ValueError(f"{path}: expected complete trials 121 through 150")
    return trials


def classify(trials, field):
    # Trial IDs are local to each recording. A repeated class on 16 rows is one decision.
    matrix = [[0] * 5 for _ in FINGERS]
    for trial in trials:
        first = trial[0]
        matrix[first["cue"] - 1][first[field] - 1] += 1
    hits = [row[i] for i, row in enumerate(matrix)]
    correct = sum(hits)
    support = [sum(row) for row in matrix]
    recalls = [h / n if n else None for h, n in zip(hits, support)]
    missing = [k for k, n in zip(FINGERS, support) if not n]
    balanced = fmean(r for r in recalls if r is not None)
    return dict(n=len(trials), correct=correct, accuracy=correct / len(trials),
                classes=list(FINGERS), confusion=matrix, support=dict(zip(FINGERS, support)),
                correct_by_class=dict(zip(FINGERS, hits)), recall=dict(zip(FINGERS, recalls)),
                missing_classes=missing, balanced_accuracy=balanced,
                balanced_accuracy_all_five=None if missing else balanced)


def metrics(ref, pred, capacity, bounded=False):
    variable = len(set(ref)) > 1 and len(set(pred)) > 1
    result = dict(n=len(ref), coverage=len(ref) / capacity,
                  mae=fmean(abs(y - x) for y, x in zip(ref, pred, strict=True)) if ref else None,
                  r=correlation(ref, pred) if variable else None)
    if bounded:
        result["out_of_range_rate"] = fmean(not unit(x) for x in pred) if pred else None
    return result


def compare(samples, centered, capacity):
    ref = [y for y, _, _ in samples]
    residual = [y for y, _ in centered]
    return dict(raw=metrics(ref, [x for _, x, _ in samples], capacity, True),
                copy=metrics(ref, [g for _, _, g in samples], capacity, True),
                residual=metrics(residual, [x for _, x in centered], capacity),
                zero_residual=metrics(residual, [0.] * len(centered), capacity))


def isolation(samples, capacity):
    # First average over available slots, then weight each evaluable trial equally.
    ref = [y for _, y, _ in samples]
    raw = [x for _, _, x in samples]
    return dict(n_trials=len(samples), n_frames=sum(n for n, _, _ in samples),
                trial_coverage=len(samples) / capacity if capacity else None,
                ref_mean=fmean(ref) if ref else None, raw_mean=fmean(raw) if raw else None,
                copy_mean=0. if samples else None,
                mae=fmean(abs(y - x) for y, x in zip(ref, raw)) if samples else None,
                zero_mae=fmean(map(abs, ref)) if samples else None,
                r=correlation(ref, raw) if len(set(ref)) > 1 and len(set(raw)) > 1 else None)


def summarize(trials):
    frames = SLOTS * len(trials)
    samples = {name: [] for name in FINGERS}
    centered = {name: [] for name in FINGERS}
    contrasts = {name: [] for name in FINGERS}
    counts = dict.fromkeys(FINGERS, 0)
    for trial in trials:
        target = trial[0]["cue"] - 1
        counts[FINGERS[target]] += 1
        ref_diff, raw_diff = [], []
        for row in trial:
            ref, raw = row["ref"], row["raw"]
            mask = [i for i, v in enumerate(ref) if v is not None]
            for i in mask:
                samples[FINGERS[i]].append((ref[i], raw[i], row["copy"]))
            if len(mask) < 2:
                continue
            ref_mean = fmean(ref[i] for i in mask)
            raw_mean = fmean(raw[i] for i in mask)
            for i in mask:
                centered[FINGERS[i]].append((ref[i] - ref_mean, raw[i] - raw_mean))
            if target in mask:
                others = [i for i in mask if i != target]
                ref_diff.append(ref[target] - fmean(ref[i] for i in others))
                raw_diff.append(raw[target] - fmean(raw[i] for i in others))
        if ref_diff:
            contrasts[FINGERS[target]].append((len(ref_diff), fmean(ref_diff), fmean(raw_diff)))

    def flatten(groups):
        return [sample for group in groups.values() for sample in group]

    return dict(n_trials=len(trials), n_frames=frames,
                classification={k: classify(trials, k) for k in CLASSIFIERS},
                fingers={k: compare(samples[k], centered[k], frames) for k in FINGERS},
                main=compare(flatten(samples), flatten(centered), 5 * frames),
                isolation=dict(pooled=isolation(flatten(contrasts), len(trials)),
                               by_cue={k: isolation(contrasts[k], counts[k]) for k in FINGERS}))


def check_selection(root, records):
    path = root / "lock.json"
    if path.exists():
        lock = read_object(path.read_text(encoding="utf-8-sig"), path)
        if (lock.get("modality") != "ECoG" or lock.get("test") != [121, 150]
                or not isinstance(lock.get("qualified"), dict)
                or lock["qualified"].keys() != records.keys()):
            raise ValueError(f"{path}: test records disagree with the locked selection")


def score(root):
    paths = sorted(root.glob("*/test.jsonl"))
    if not paths:
        raise ValueError(f"{root}: no record/test.jsonl exports")
    hashes = {}
    recordings = {p.parent.name: load(p, hashes) for p in paths}
    check_selection(root, recordings)
    result = dict(
        dataset="Miller fingerflex", modality="ECoG", sha256=hashes,
        classification_definition="One decision per trial. Rows are cues, columns predictions. "
                                  "Balanced accuracy averages recalls over supported classes.",
        continuous_definition="Unclipped estimates. Count one observation per valid digit and frame. "
                              "Subtract each vector's mean over the same valid digits, minimum two.",
        isolation_definition="Cued digit minus the mean of other valid digits. Average within each "
                             "trial, then across trials. A copied whole-hand value gives zero.",
        by_record={name: summarize(group) for name, group in recordings.items()},
        pooled=summarize([trial for group in recordings.values() for trial in group]))
    write_json(root / "scores.json", result)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    args = parser.parse_args()
    try:
        pooled = score(args.root)["pooled"]
    except (ValueError, OverflowError, OSError) as exc:
        parser.error(str(exc))
    print("ECoG trials", pooled["n_trials"], "accuracy",
          {k: m["accuracy"] for k, m in pooled["classification"].items()})
    print("MAE", {k: m["mae"] for k, m in pooled["main"].items()})
