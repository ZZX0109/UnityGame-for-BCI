"""M3c. Select on the original four subjects. Never pool their scores with new participants."""
import argparse
import csv
import json
from pathlib import Path
import sys

import mne
import numpy as np
from scipy.signal import butter, sosfilt
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import finger_mi as mi
import finger_mi_check as audit
from finger_mi_extra_fetch import targets
from finger_mi_replication import paired_interval

DEV = tuple(f"sub-{i:02}" for i in range(1, 5))
NEW = tuple(f"sub-{i:02}" for i in range(5, 21))
POSTERIOR = ("PO7", "PO3", "POz", "PO2", "PO8", "O1", "Oz", "O2")
FS = mi.FS
CANDIDATES = ("relative_bands", "power", "spatial", "spatial_split", "slow", "ensemble",
              "central_evoked", "fusion")
CONTROLS = ("precue", "central_evoked", "posterior_evoked")
FEATURES = ("power", "spatial", "spatial_split", "slow")
BASE = "relative_bands"


def paths(root, subject, run):
    mi.check(subject in DEV + NEW and run in (1, 2), "Invalid source")
    stem = f"{subject}_task-random_run-{run:02}_"
    return {s: root/subject/"eeg"/(stem+s)
            for s in ("eeg.edf", "channels.tsv", "events.tsv", "eeg.json")}


def logcov(x):
    """Per-trial log Euclidean covariance. Regularize before the matrix log."""
    x = x - x.mean(axis=2, keepdims=True)
    c = x @ x.transpose(0, 2, 1) / x.shape[2]
    n = c.shape[1]
    trace = np.trace(c, axis1=1, axis2=2)
    mi.check(np.all(trace > 0), "Flat EEG")
    c = .95 * c / trace[:, None, None] + np.eye(n) * (.05 / n)
    values, vectors = np.linalg.eigh(c)
    m = (vectors * np.log(values)[:, None, :]) @ vectors.transpose(0, 2, 1)
    r, k = np.triu_indices(n)
    return m[:, r, k] * np.where(r == k, 1., np.sqrt(2.))


def temporal(x, bins):
    return x.reshape(len(x), -1, bins, x.shape[2]//bins).mean(axis=-1).reshape(len(x), -1)


def features(data, onsets):
    """Classify the cue. Posterior responses never enter a central-channel model."""
    n = len(mi.CHANNELS)
    mi.check(data.shape[0] == n + len(POSTERIOR) and np.isfinite(data).all(), "Bad EEG")
    bank = mi.features(data[:n], onsets)
    mi.check(onsets[0] >= 3*FS, "Missing pre-cue period")

    def segment(x, start, end):
        return np.stack([x[:, t+start:t+end] for t in onsets])

    def band(x, lo, hi):
        return sosfilt(butter(4, (lo, hi), btype="bandpass", fs=FS, output="sos"), x)

    central = data[:n] - data[:n].mean(axis=0)
    back = data[n:] - data[n:].mean(axis=0)
    low = band(central, .5, 12)
    bank["central_evoked"] = temporal(segment(low, 0, FS), 16)
    bank["posterior_evoked"] = temporal(segment(band(back, .5, 12), 0, FS), 16)
    bank["slow"] = temporal(segment(low, FS, 5*FS), 16)
    bank["precue"] = temporal(segment(low, -FS, 0), 16)
    cov, split, power = [], [], []
    for lo, hi in ((8, 13), (13, 20), (20, 30)):
        x = segment(band(central, lo, hi), FS, 5*FS)
        power.append(np.log(np.maximum(1e-12, x.var(axis=2))))
        cov.append(logcov(x))
        split.extend(logcov(v) for v in np.split(x, 2, axis=2))
    for name, values in (("power", power), ("spatial", cov), ("spatial_split", split)):
        bank[name] = np.concatenate(values, axis=1)
    return bank


def read(root, subject, run):
    p = paths(root, subject, run)
    side = mi.load(p["eeg.json"])
    mi.check(side["TaskName"] == "RandomCueOrder" and side["SamplingFrequency"] == FS, "Task mismatch")
    with p["channels.tsv"].open(encoding="utf-8-sig") as f:
        channel = list(csv.DictReader(f, delimiter="\t"))
    names = [c["name"] for c in channel]
    idx = mi.electrode_indices(names) + [names.index(k) for k in POSTERIOR]
    mi.check(all(channel[i]["type"] == "EEG" for i in idx), "Not scalp EEG")
    with p["events.tsv"].open(encoding="utf-8-sig") as f:
        mi.check(f.readline().split() == ["onset", "duration", "trial_type"], "Events format")
        table = np.loadtxt(f)
    with mne.io.read_raw_edf(p["eeg.edf"], verbose="ERROR") as raw:
        mi.check(raw.ch_names == names and raw.info["sfreq"] == FS, "EDF channel mismatch")
        onsets, y = mi.events(table, raw.get_data(picks=["Marker"])[0]*1e6)
        audit.blocked(y[None, :])
        x = features(raw.get_data(picks=idx)*1e6, onsets)
    return x, y, onsets, {k.relative_to(root).as_posix(): mi.digest(k) for k in p.values()}


def train(x, y):
    # Match the previous 60-trial budget even though an extra 15 labels are available.
    return {k: mi.train(v, y) for k, v in x.items()}


def infer(models, x):
    prob = {k: mi.predict(m, x[k]) for k, m in models.items()}
    prob["ensemble"] = np.mean([prob[k] for k in FEATURES], axis=0)
    prob["fusion"] = (prob[BASE] + prob["central_evoked"]) / 2
    return prob


def development(root):
    correct, sources = {}, {}
    for subject in DEV:
        x, y, _, h = read(root, subject, 1)
        xt, yt, _, ht = read(root, subject, 2)
        sources.update(h | ht)
        p = infer(train(x, y), xt)
        correct[subject] = {k: int((v.argmax(axis=1) == yt).sum()) for k, v in p.items()}
    totals = {k: sum(row[k] for row in correct.values()) for k in correct[DEV[0]]}
    mi.check(totals["broadband"] == 61 and totals[BASE] == 70, "Previous baseline changed")
    best = max(CANDIDATES, key=totals.get)
    return dict(correct=correct, totals=totals, selected=best, sources=sources)


def code_hashes():
    return {p.name: mi.digest(p) for p in map(Path, (__file__, mi.__file__, audit.__file__,
            Path(__file__).with_name("finger_mi_replication.py")))}


def verify_inputs(root, subjects, test):
    for k, sha in targets(test, subjects).items():
        mi.check(mi.digest(root/k) == sha, f"Incomplete or changed source: {k}")


def lock(root, out, group):
    mi.check(not out.exists() or not any(out.iterdir()), "Choose a fresh experiment folder")
    desc = mi.load(root/"dataset_description.json")
    mi.check(desc["DatasetDOI"] == "doi:"+mi.DOI and desc["License"] == "CC0", "Dataset mismatch")
    subjects = NEW[(group-1)*4:group*4]
    verify_inputs(root, subjects, False)
    protocol = dict(doi=mi.DOI, authors=mi.PROTOCOL["authors"], license="CC0", selection_people=DEV,
                    evaluation_people=subjects, split="Within each new person R01 1-60 -> all R02",
                    exclusion="Nonstandard duration, unexpected montage or missing five-trial blocks. "
                              "Record training exclusions. Never replace a failed test subject.",
                    candidates=CANDIDATES, exploratory="Original four R02 reused to choose features.",
                    primary="Exact whole-run cue accuracy of selected method vs relative_bands",
                    limits="Unknown hand, no glove. Early cue responses may encode visual processing. "
                           "Only scalp channels FC/C/CP enter candidates. No finger actuation.")
    dev = development(root)
    sources, models, excluded = {}, {}, {}
    for subject in subjects:
        p = paths(root, subject, 1)
        if mi.load(p["eeg.json"])["RecordingDuration"] != 916 or p["eeg.edf"].stat().st_size != 60985856:
            excluded[subject] = dict(reason="Incomplete R01", bytes=p["eeg.edf"].stat().st_size)
            sources.update({k.relative_to(root).as_posix(): mi.digest(k) for k in p.values()})
            continue
        x, y, _, hashes = read(root, subject, 1)
        sources.update(hashes)
        models[subject] = train(x, y)
    edfs = [v for k, v in (dev["sources"] | sources).items() if k.endswith(".edf")]
    mi.check(models and len(set(edfs)) == len(edfs), "Empty cohort or repeated EEG")
    mi.save(out/"protocol.json", protocol)
    mi.save(out/"development.json", dev)
    mi.save(out/"models.json", dict(models=models, excluded=excluded, sources=sources))
    mi.save(out/"lock.json", dict(code=code_hashes(), files={name: mi.digest(out/name)
            for name in ("protocol.json", "development.json", "models.json")}))
    print("Locked", list(models), excluded, dev["selected"], dev["totals"])


def locked(root, out):
    lock = mi.load(out/"lock.json")
    mi.check(lock["code"] == code_hashes() and
             set(lock["files"]) == {"protocol.json", "development.json", "models.json"}
             and all(mi.digest(out/k) == h for k, h in lock["files"].items()), "Changed lock")
    dev, frozen = mi.load(out/"development.json"), mi.load(out/"models.json")
    sources = dev["sources"] | frozen["sources"]
    mi.check(all(mi.digest(root/name) == h for name, h in sources.items()), "Changed source")
    return dev["selected"], frozen["models"], set(sources.values())


def metrics(y, decisions, selected, draws=audit.DRAWS):
    audit.blocked(y)
    chance = audit.permutation(y, decisions, draws)
    rows = {}
    for name, pred in decisions.items():
        confusion = np.bincount((5*y+pred).ravel(), minlength=25).reshape(5, 5)
        rows[name] = dict(chance[name], confusion=confusion.tolist(),
                          recall=dict(zip(mi.DIGITS, (np.diag(confusion)/confusion.sum(1)).tolist())),
                          hits_per_subject=(y == pred).sum(axis=1).tolist())
    return dict(methods=rows, selected=selected, baseline=BASE,
                difference=paired_interval(y, decisions[BASE], decisions[selected], draws),
                paired=audit.paired(y, decisions[BASE], decisions[selected]),
                notes="One prediction per trial. Permute labels within five-trial blocks. "
                      "Subject-conditional paired block bootstrap. Only the locked comparison is primary.")


def evaluate(root, out):
    mi.check(not (out/"test").exists(), "Test already scored")
    selected, models, seen = locked(root, out)
    verify_inputs(root, tuple(models), True)
    truth, estimates, files, preds, refs = [], {}, {}, [], []
    for subject, model in models.items():
        x, y, onsets, hashes = read(root, subject, 2)
        sha = next(h for name, h in hashes.items() if name.endswith(".edf"))
        mi.check(sha not in seen, "Duplicate evaluation EEG")
        seen.add(sha)
        files.update(hashes)
        probabilities = infer(model, x)
        truth.append(y)
        for k, v in probabilities.items():
            estimates.setdefault(k, []).append(v.argmax(axis=1))
        for i, (cue, t) in enumerate(zip(y, onsets, strict=True)):
            key = dict(subject=subject, run=2, seq=i+1, trial_id=f"{subject}-R02-{i+1:03}",
                       hand=None, cue_sample=int(t), stop_sample_exclusive=int(t+5*FS))
            preds.append(dict(key, probabilities={k: v[i].tolist() for k, v in probabilities.items()}))
            refs.append(dict(key, cue=mi.DIGITS[cue]))
    result = metrics(np.stack(truth), {k: np.stack(v) for k, v in estimates.items()}, selected)
    target = out/"test"
    mi.save(target/"scores.json", dict(result, subjects=list(models), files=files,
                                      lock=mi.digest(out/"lock.json")))
    for name, records in (("predictions", preds), ("reference", refs)):
        with (target/(name+".jsonl")).open("x", encoding="utf-8") as f:
            f.writelines(json.dumps(row, allow_nan=False)+"\n" for row in records)
    print("Evaluation", {k: v["correct"] for k, v in result["methods"].items()}, result["difference"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=("lock", "evaluate"))
    parser.add_argument("--data", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--group", type=int, choices=range(1, 5), required=True)
    args = parser.parse_args()
    root = args.data/"ds008446"
    directory = args.out/f"group{args.group}"
    with threadpool_limits(limits=1):
        if args.stage == "lock":
            lock(root, directory, args.group)
        else:
            evaluate(root, directory)
