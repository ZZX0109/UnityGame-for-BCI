"""Fixed replication of ds008446 sub-01/02 methods on sub-03/04 only.

Run lock before evaluate. --original points to the untouched sub-01/02 experiment.
The new pair is the replication. Pooling with the original pair is descriptive.
"""

import argparse
import importlib.util
from pathlib import Path
import sys

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import finger_mi as mi
import finger_mi_check as audit

NEW = ("sub-03", "sub-04")
BASE, CANDIDATE = "broadband", "relative_bands"
PROTOCOL = dict(mi.PROTOCOL, subjects=NEW, validation="R01 trials 61-75 unused",
                selection="Fixed relative_bands vs broadband from sub-01/02. No parameter search or refit.",
                analysis="New pair primary. All four descriptive. Paired two-sided exact McNemar and "
                         "percentile CI for accuracy difference, resampling whole consecutive five-trial "
                         "blocks within each person. Participants fixed. Chance test permutes labels within blocks.",
                draws=audit.DRAWS, seed=audit.SEED)


def isolated(module):
    """Use the original locked source without mutating its singleton or its file hash."""
    spec = importlib.util.spec_from_file_location("_replica_" + module.__name__, module.__file__)
    result = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(result)
    return result


def replica():
    # The original scripts bind the cohort at module scope and verify their own file hashes.
    decoder, validator = isolated(mi), isolated(audit)
    decoder.SUBJECTS = NEW
    decoder.PROTOCOL = PROTOCOL
    validator.mi = decoder
    return decoder, validator


def originals(data, original):
    record = mi.load(original/"audit.json")
    audit.verify(data, original)
    mi.check(record["chosen"] == CANDIDATE and record["baseline"] == BASE
             and record["script_sha256"] == mi.digest(Path(audit.__file__))
             and set(record["sources"]) == {"lock.json", "test/audit.json",
                                             "test/predictions.jsonl", "test/reference.jsonl"}
             and all(mi.digest(original/name) == value for name, value in record["sources"].items()),
             "Original experiment changed")
    return dict(original_audit=mi.digest(original/"audit.json"),
                decoder=mi.digest(Path(mi.__file__)), validator=record["script_sha256"],
                replication=mi.digest(Path(__file__)))


def lock(data, original, out):
    mi.check(not out.exists() or not any(out.iterdir()), "New empty replication folder required")
    identity = originals(data, original)
    decoder, _ = replica()
    mi.save(out/"protocol.json", PROTOCOL)
    models, sources = {}, {}
    for subject in NEW:
        x, y, _, hashes = decoder.read(data, subject, 1)
        audit.blocked(y[None, :])
        models[subject] = {m: decoder.train(x[m], y) for m in (BASE, CANDIDATE)}
        sources.update(hashes)
    mi.check(len({h for k, h in sources.items() if k.endswith(".edf")}) == len(NEW), "Duplicate R01")
    mi.save(out/"frozen.json", dict(sources=sources, models=models, chosen=CANDIDATE))
    mi.save(out/"lock.json", dict(identity=identity, protocol=mi.digest(out/"protocol.json"),
                                  frozen=mi.digest(out/"frozen.json")))
    print("Locked", NEW, CANDIDATE, "vs", BASE)


def paired_interval(labels, baseline, candidate, draws=audit.DRAWS):
    """Resample a complete paired block per draw position. No subject pooling before sampling."""
    audit.blocked(labels)
    mi.check(labels.shape == baseline.shape == candidate.shape, "Paired trial mismatch")
    change = (candidate == labels).astype(float) - (baseline == labels).astype(float)
    blocks = change.reshape(len(labels), -1, 5).mean(axis=2)
    rng = np.random.default_rng(audit.SEED)
    samples = np.zeros(draws)
    for row in blocks:
        samples += rng.choice(row, size=(draws, len(row))).mean(axis=1) / len(blocks)
    return dict(delta=float(change.mean()), block_bootstrap_95=np.quantile(samples, [.025, .975]).tolist())


def summarize(subjects, truth, predictions):
    mi.check(len(subjects) == len(truth) and len(set(subjects)) == len(subjects), "Duplicate subject")
    a, b = predictions[BASE], predictions[CANDIDATE]
    return dict(subjects=subjects, n=int(truth.size), chance=audit.permutation(truth, predictions),
                paired=audit.paired(truth, a, b), difference=paired_interval(truth, a, b),
                per_subject={sub: dict(baseline_correct=int((a[i] == truth[i]).sum()),
                                       candidate_correct=int((b[i] == truth[i]).sum()), n=len(truth[i]),
                                       paired=audit.paired(truth[i], a[i], b[i]))
                             for i, sub in enumerate(subjects)})


def evaluate(data, original, out):
    mi.check(not (out/"test").exists() and not (out/"audit.json").exists(), "Existing R02 results")
    record = mi.load(out/"lock.json")
    mi.check(record["identity"] == originals(data, original)
             and record["protocol"] == mi.digest(out/"protocol.json")
             and record["frozen"] == mi.digest(out/"frozen.json"), "Changed replication lock")
    frozen = mi.load(out/"frozen.json")
    decoder, validator = replica()
    hashes = {p.relative_to(data).as_posix(): mi.digest(p) for s in NEW
              for p in decoder.source_files(data, s, 1).values()}
    mi.check(frozen["sources"] == hashes and frozen["chosen"] == CANDIDATE
             and set(frozen["models"]) == set(NEW), "Changed R01 inputs")
    originals_edf = {h for path in (original/"frozen.json", original/"test"/"audit.json")
                     for key, h in mi.load(path)["sources"].items() if key.endswith(".edf")}
    replication_edf = {mi.digest(decoder.source_files(data, s, n)["eeg.edf"])
                       for s in NEW for n in (1, 2)}
    mi.check(len(originals_edf | replication_edf) == 8, "Duplicate recording across cohorts")
    _, initial, earlier = audit.records(original)
    scores, files, _ = decoder.process(data, out, 2, frozen)
    mi.save(out/"test"/"audit.json", dict(lock=mi.digest(out/"lock.json"), sources=files,
                                          chosen=CANDIDATE, selected_results=scores[CANDIDATE]))
    _, truth, predictions = validator.records(out)
    replication = summarize(NEW, truth, predictions)
    combined = summarize(mi.SUBJECTS + NEW, np.vstack((initial, truth)),
                         {m: np.vstack((earlier[m], predictions[m])) for m in mi.METHODS})
    sources = {k: mi.digest(out/k) for k in
               ("lock.json", "test/audit.json", "test/predictions.jsonl", "test/reference.jsonl")}
    mi.save(out/"audit.json", dict(
        replication=replication, descriptive_combined=combined, sources=sources,
        methods=PROTOCOL["analysis"], draws=audit.DRAWS, seed=audit.SEED,
        difference="Candidate minus baseline accuracy. Percentile CI conditional on these people.",
        limits="Single-finger visual cue labels only. Within-person correlation may affect trial-level "
               "McNemar tests. Bootstrap assumes exchangeable blocks. No population-level inference."))
    for name, stats in (("replication", replication), ("descriptive_combined", combined)):
        print(name, stats["chance"], stats["paired"], stats["difference"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=["lock", "evaluate"])
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--original", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        (lock if args.stage == "lock" else evaluate)(args.data/"ds008446", args.original, args.out)
