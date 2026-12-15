"""Post hoc R02 checks on frozen ds008446 models. Never fit or select a classifier.

python Tools/EEGHand/finger_mi_check.py --data ../EEG-Data/FingerMI --root ../EEG-Evidence/M3b/FingerMI
"""
import argparse
import json
from pathlib import Path
import sys

import mne
import numpy as np
from scipy.stats import binomtest
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import finger_mi as mi

SEED = 8446
DRAWS = 99_999
PREFIXES = (1, 38, 75)
BASE, CANDIDATE = mi.METHODS


def blocked(labels):
    """Reject any unexpected randomization structure instead of falling back to free shuffling."""
    mi.check(labels.ndim == 2 and labels.shape[1] % 5 == 0, "Expected whole five-trial blocks")
    blocks = labels.reshape(len(labels), -1, 5)
    mi.check(np.all(np.sort(blocks, axis=-1) == np.arange(5)), "Unbalanced five-trial block")
    return blocks


def randomizations(blocks, rng, count):
    # Uniform permutations along the final axis, independently per person, block and draw.
    return rng.permuted(np.broadcast_to(blocks, (count, *blocks.shape)), axis=-1)


def permutation(labels, estimates, draws=DRAWS):
    blocks = blocked(labels)
    rng = np.random.Generator(np.random.PCG64(SEED))
    observed = {name: int((pred == labels).sum()) for name, pred in estimates.items()}
    exceedances = {name: 0 for name in estimates}
    for start in range(0, draws, 1000):
        shuffled = randomizations(blocks, rng, min(1000, draws-start))
        for name, pred in estimates.items():
            mi.check(pred.shape == labels.shape, "Prediction shape")
            count = (shuffled == pred.reshape(blocks.shape)).sum(axis=(1, 2, 3))
            exceedances[name] += int(np.count_nonzero(count >= observed[name]))
    return {m: dict(correct=k, n=labels.size, accuracy=k/labels.size,
                    null_at_least_observed=exceedances[m], p_greater=(1+exceedances[m])/(1+draws))
            for m, k in observed.items()}


def paired(labels, base, candidate):
    mi.check(labels.shape == base.shape == candidate.shape, "Unmatched trials")
    a, b = labels == base, labels == candidate
    lost, gained = int((a & ~b).sum()), int((b & ~a).sum())
    p = binomtest(gained, gained + lost, .5, alternative="two-sided").pvalue if gained+lost else 1.
    return dict(both_correct=int((a & b).sum()), both_wrong=int((~a & ~b).sum()),
                baseline_only=lost, candidate_only=gained, p_exact_two_sided=float(p))


def records(root):
    """Pair by the complete ordered prediction key. No input label is used for inference."""
    def lines(name):
        text = (root/"test"/(name+".jsonl")).read_text(encoding="utf-8")
        return [json.loads(line) for line in text.splitlines()]

    predictions, reference = lines("predictions"), lines("reference")
    mi.check(len(predictions) == len(reference) == len(mi.SUBJECTS) * mi.N, "Incomplete R02")
    for i, (pred, ref) in enumerate(zip(predictions, reference, strict=True)):
        seq = 1 + i % mi.N
        sub = mi.SUBJECTS[i//mi.N]
        time = 21 + (seq - 1)*12
        key = dict(subject=sub, run=2, seq=seq, trial_id=f"{sub}-R02-{seq:03}", time_s=time)
        mi.check(all(pred[k] == ref[k] == v for k, v in key.items())
                 and ref["cue_sample"] == (time-5)*mi.FS and "cue" not in pred, "R02 identity mismatch")
    shape = (len(mi.SUBJECTS), mi.N)
    labels = np.asarray([mi.DIGITS.index(r["cue"]) for r in reference]).reshape(shape)
    estimates = {m: np.asarray([mi.DIGITS.index(r["predictions"][m]) for r in predictions]).reshape(shape)
                 for m in mi.METHODS}
    blocked(labels)
    return predictions, labels, estimates


def change_markers(table, marker, rng):
    """Reassign complete six-second markers within each block. Leave all onsets unchanged."""
    onsets, labels = mi.events(table, marker)
    replacement = np.concatenate([np.roll(block, rng.integers(1, 5))
                                  for block in blocked(labels[None, :])[0]])
    t, m = table.copy(), marker.copy()
    for s, label in zip(onsets, replacement, strict=True):
        t[s-10*mi.FS:s-4*mi.FS, 2] = m[s:s+6*mi.FS] = label + 3
    changed, y = mi.events(t, m)
    mi.check(np.array_equal(changed, onsets) and np.all(y != labels), "Marker control failed")
    return changed


def controls(data, subject, models, predictions, labels):
    paths = mi.source_files(data, subject, 2)
    table = np.loadtxt(paths["events.tsv"], skiprows=1)
    with mne.io.read_raw_edf(paths["eeg.edf"], verbose="ERROR") as raw:
        marker = raw.get_data(picks=["Marker"])[0] * 1e6
        eeg = raw.get_data(picks=mi.electrode_indices(raw.ch_names)) * 1e6
    onsets, truth = mi.events(table, marker)
    mi.check(np.array_equal(truth, labels), "Reference no longer matches raw Marker")

    def infer(signal, boundaries):
        return mi.decisions(models, mi.features(signal, boundaries), subject, 2, boundaries, 0)

    original = infer(eeg, onsets)
    mi.check(original == predictions, "Frozen model does not reproduce all recorded probabilities")
    rng = np.random.default_rng(SEED + int(subject[-2:]))
    altered = change_markers(table, marker, rng)
    mi.check(infer(eeg, altered) == original, "Marker intervention changed predictions")
    checks = []
    for n in PREFIXES:
        # The first sample outside the task window is the first one we may scramble.
        first = onsets[n-1] + 5*mi.FS
        changed = eeg.copy()
        changed[:, first:] = rng.permutation(eeg[:, first:], axis=1)
        mi.check(not np.array_equal(eeg, changed), "Ineffective future intervention")
        replay = infer(changed, onsets)
        mi.check(replay[:n] == original[:n], "Future data changed earlier outputs")
        later = sum(a != b for a, b in zip(replay[n:], original[n:], strict=True))
        mi.check(n == mi.N or later > 0, "Future intervention had no downstream effect")
        checks.append(dict(prefix=n, first_scrambled_sample=int(first), changed_prefix=0,
                           changed_later_probability_vectors=later))
    return dict(matched_originals=len(original), reassigned_cues=len(original),
                changed_after_marker_shuffle=0, future_checks=checks)


def verify(data, root):
    lock = mi.load(root/"lock.json")
    run = mi.load(root/"test"/"audit.json")
    mi.check(lock["script"] == mi.digest(Path(mi.__file__))
             and run["lock"] == mi.digest(root/"lock.json")
             and set(lock["files"]) == {"protocol.json", "frozen.json", "validation/scores.json"}
             and all(mi.digest(root/k) == h for k, h in lock["files"].items()), "Model lock mismatch")
    frozen = mi.load(root/"frozen.json")
    mi.check(frozen["chosen"] == run["chosen"] == CANDIDATE, "Unexpected model selection")
    for number, manifest in ((1, frozen), (2, run)):
        expected = {p.relative_to(data).as_posix(): mi.digest(p) for subject in mi.SUBJECTS
                    for p in mi.source_files(data, subject, number).values()}
        mi.check(expected == manifest["sources"], "Changed EEG source")
    return frozen["models"]


def audit(data, root):
    models = verify(data, root)
    preds, labels, estimates = records(root)
    interventions = {}
    for i, subject in enumerate(mi.SUBJECTS):
        interventions[subject] = controls(data, subject, models[subject], preds[i*mi.N:(i+1)*mi.N], labels[i])
    random = permutation(labels, estimates)
    comparison = paired(labels, estimates[BASE], estimates[CANDIDATE])
    result = dict(
        scope="Exploratory post hoc comparisons, two individuals, random condition R02. No refit.",
        chosen=CANDIDATE, baseline=BASE, script_sha256=mi.digest(Path(__file__)),
        sources={k: mi.digest(root/k) for k in
                 ("lock.json", "test/audit.json", "test/predictions.jsonl", "test/reference.jsonl")},
        design=dict(subjects=mi.SUBJECTS, blocks_each=mi.N//5, trials_per_block=5, labels=mi.DIGITS,
                    support_per_digit_per_person=mi.N//5, each_digit_once_per_block=True),
        null="Fixed predictions. Independently permute cue identities within each observed group of five. "
             "Assumes within-block exchangeability. One-sided count >= observed with plus-one correction. "
             "Five balanced classes give expected accuracy 0.2. Baseline is descriptive. No multiplicity adjustment.",
        generator="PCG64", seed=SEED, draws=DRAWS, permutation=random,
        mcnemar=dict(pooled=comparison, by_subject={
            sub: paired(labels[i], estimates[BASE][i], estimates[CANDIDATE][i])
            for i, sub in enumerate(mi.SUBJECTS)}),
        caution="Exact McNemar uses independent discordant pairs. Same-subject trials may be dependent. "
                "These trial-level tests cannot establish generalization to new participants or isolate MI from vision.",
        controls=interventions,
        intervention="Both model outputs including all probabilities compared exactly. Reassign complete cue "
                     "markers and event values together, preserve EEG and cue boundaries. Separately permute "
                     "future EEG samples from each decision cutoff, preserving earlier EEG and markers.")
    mi.save(root/"audit.json", result)
    print(json.dumps(dict(permutation=random, mcnemar=comparison, controls=interventions), indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        audit(args.data / "ds008446", args.root)
