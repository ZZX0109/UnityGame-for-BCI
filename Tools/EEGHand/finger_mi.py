"""OpenNeuro ds008446. Random-cue scalp EEG, five MI classes, no motion targets.

python Tools/EEGHand/finger_mi.py lock --data ../EEG-Data/FingerMI --out ../EEG-Evidence/M3b/FingerMI
python Tools/EEGHand/finger_mi.py evaluate --data ../EEG-Data/FingerMI --out ../EEG-Evidence/M3b/FingerMI

Use sub-01/02 task-random run-01/02 EDF, channel, sidecar and event files under
<data>/ds008446. The presentation order, trigger value and handedness are never
features. A cue denotes a prompted digit, not a verified movement or hand side.
"""

import argparse
import csv
import hashlib
import json
from pathlib import Path

import mne
import numpy as np
from scipy.signal import butter, sosfilt, welch
from scipy.special import softmax
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import confusion_matrix, f1_score
from sklearn.preprocessing import StandardScaler
from threadpoolctl import threadpool_limits


FS = 512
N = 75
TRAIN = 60
SUBJECTS = ("sub-01", "sub-02")
DIGITS = ("thumb", "index", "middle", "ring", "little")
CHANNELS = tuple(row + col for row in ("FC", "C", "CP") for col in ("5", "3", "1", "z", "2", "4", "6"))
METHODS = ("broadband", "relative_bands")
SOURCE = "https://s3.amazonaws.com/openneuro.org/ds008446/"
DOI = "10.18112/openneuro.ds008446.v1.0.1"
PROTOCOL = dict(
    doi=DOI, license="CC0", authors="Laura Marie Damm, Dai Jiang, Andreas Demosthenous",
    source=SOURCE, subjects=SUBJECTS, task="random", labels=DIGITS, hand=None,
    train="R01 trials 1-60", validation="R01 trials 61-75", test="R02 trials 1-75",
    selection="Higher pooled validation balanced accuracy. Ties favor broadband. No refit.",
    schedule="No sequential runs. One decision per trial. Unique sample windows. No history of cues.",
    timing="round(events.tsv onset * 512**2), verified against EDF Marker, then collapse 6 s cues",
    features="21 FC/C/CP EEG channels. Causal 4th order 8-30 Hz Butterworth per run, "
             "then instantaneous median reference. Welch 1 s Hann, half overlap, task [1,5) s.",
    channels=CHANNELS, broadband="log power 8-30 Hz",
    relative_bands="log task/fixation power ratios at 8-13, 13-20, 20-30 Hz. Fixation [-2.5,-0.5) s.",
    classifier="Per subject StandardScaler and balanced L2 multinomial logistic regression, C=0.1.",
    interpretation="Prompt identity only. Visual cues can confound MI. No glove, verified movement "
                   "or confirmed hand side. Uniform guessing has expected balanced accuracy 0.2.")


def check(condition, reason):
    if not condition:
        raise ValueError(reason)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def save(path, data):
    path.parent.mkdir(exist_ok=True, parents=True)
    with path.open("x", encoding="utf-8") as stream:
        json.dump(data, stream, ensure_ascii=False, indent=2, allow_nan=False)
        stream.write("\n")


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def source_files(root, subject, run):
    check(subject in SUBJECTS and run in (1, 2), "Outside the predefined cohort")
    prefix = f"{subject}_task-random_run-{run:02}_"
    return {suffix: root / subject / "eeg" / (prefix + suffix)
            for suffix in ("eeg.edf", "eeg.json", "channels.tsv", "events.tsv")}


def events(table, marker):
    """A sample-level trigger table. Its onset field is seconds divided by 512 again."""
    check(table.shape == (906 * FS, 3) and marker.shape == (916 * FS,), "Truncated recording")
    samples = np.arange(10 * FS, 916 * FS)
    check(np.allclose(table[:, 0] * FS**2, samples, atol=1e-4, rtol=0)
          and np.all(table[:, 1] == 0), "Invalid event sample clock")
    codes = table[:, 2].astype(int)
    check(np.array_equal(table[:, 2], codes) and np.allclose(marker[:10 * FS], 0, atol=.001)
          and np.allclose(marker[samples], codes, atol=.001), "EDF Marker differs from event table")
    # There is one more (white, fixation) pair after trial 75.
    phases = codes.reshape(-1, 3 * FS)
    check(np.all(phases[::4] == 1) and np.all(phases[1::4] == 2), "Invalid fixation sequence")
    cue = phases[2::4, 0]
    check(np.all(phases[2::4] == cue[:, None]) and np.all(phases[3::4] == cue[:, None])
          and np.all((cue >= 3) & (cue <= 7)) and len(set(cue)) == 5, "Invalid digit cue")
    check(not np.array_equal(cue[5:], cue[:-5]), "Sequential condition is excluded")
    return samples[6 * FS::12 * FS], cue - 3


def electrode_indices(channels):
    check(len(channels) == 65 and len(set(channels)) == 65
          and channels[-3:] == ["Ref1", "Ref2", "Marker"]
          and set(CHANNELS).issubset(channels[:62]), "Wrong scalp montage")
    return [channels.index(name) for name in CHANNELS]


def features(eeg, onsets):
    """Only EEG and cue boundaries. Causal filtering never reads a later sample."""
    check(eeg.shape[0] == len(CHANNELS) and np.isfinite(eeg).all(), "Expected finite central EEG")
    check(len(onsets) > 0 and onsets[0] >= 5*FS//2 and onsets[-1]+5*FS <= eeg.shape[1]
          and (np.diff(onsets) >= 12 * FS).all(), "Incomplete or overlapping trial windows")
    signal = sosfilt(butter(4, (8, 30), btype="bandpass", fs=FS, output="sos"), eeg)
    signal -= np.median(signal, axis=0)

    def spectrum(start, stop):
        windows = np.stack([signal[:, s+start:s+stop] for s in onsets])
        return welch(windows, fs=FS, window="hann", nperseg=FS, noverlap=FS//2)

    frequencies, task = spectrum(FS, 5*FS)
    _, fixation = spectrum(-5*FS//2, -FS//2)

    def power(psd, lo, hi):
        selected = (frequencies >= lo) & (frequencies < hi)
        return np.log(np.maximum(1e-20, psd[:, :, selected].sum(axis=2)))

    ratios = [power(task, a, b) - power(fixation, a, b) for a, b in ((8, 13), (13, 20), (20, 30))]
    return dict(broadband=power(task, 8, 30), relative_bands=np.concatenate(ratios, axis=1))


def read(root, subject, run):
    paths = source_files(root, subject, run)
    sidecar = load(paths["eeg.json"])
    check(sidecar["TaskName"] == "RandomCueOrder" and sidecar["SamplingFrequency"] == FS,
          "Expected random cues at 512 Hz")
    with paths["channels.tsv"].open(encoding="utf-8-sig") as stream:
        channels = list(csv.DictReader(stream, delimiter="\t"))
    names = [c["name"] for c in channels]
    indices = electrode_indices(names)
    check(all(channels[i]["type"] == "EEG" for i in indices), "Non-EEG feature channel")
    with paths["events.tsv"].open(encoding="utf-8-sig") as stream:
        check(stream.readline().split() == ["onset", "duration", "trial_type"], "Event table layout")
        table = np.loadtxt(stream)
    with mne.io.read_raw_edf(paths["eeg.edf"], verbose="ERROR") as raw:
        check(raw.ch_names == names and raw.info["sfreq"] == FS, "EDF metadata mismatch")
        onsets, labels = events(table, raw.get_data(picks=["Marker"])[0] * 1e6)
        x = features(raw.get_data(picks=indices) * 1e6, onsets)
    files = {p.relative_to(root).as_posix(): digest(p) for p in paths.values()}
    return x, labels, onsets, files


def train(x, y):
    check(len(y) == N and x.shape[0] == N and set(y[:TRAIN]) == set(range(5)), "Training split")
    scaler = StandardScaler().fit(x[:TRAIN])
    model = LogisticRegression(C=.1, max_iter=1000, class_weight="balanced", random_state=42)
    model.fit(scaler.transform(x[:TRAIN]), y[:TRAIN])
    # Save numeric parameters only. Evaluation uses no estimator fit or pickle.
    return dict(mean=scaler.mean_.tolist(), scale=scaler.scale_.tolist(),
                weights=model.coef_.tolist(), bias=model.intercept_.tolist())


def predict(model, x):
    logits = ((x - model["mean"]) / model["scale"]) @ np.asarray(model["weights"]).T + model["bias"]
    check(logits.shape == (len(x), 5) and np.isfinite(logits).all(), "Invalid classifier")
    return softmax(logits, axis=1)


def decisions(models, x, subject, run, onsets, start):
    probabilities = {m: predict(models[m], x[m][start:]) for m in METHODS}
    output = []
    for k in range(start, len(onsets)):
        values = {m: p[k-start].tolist() for m, p in probabilities.items()}
        output.append(dict(subject=subject, run=run, trial_id=f"{subject}-R{run:02}-{k+1:03}",
                           seq=k+1, time_s=float(onsets[k]/FS + 5), hand=None,
                           confidence={m: max(v) for m, v in values.items()},
                           predictions={m: DIGITS[np.argmax(v)] for m, v in values.items()},
                           probabilities=values))
    return output


def score(rows):
    result = {}
    for subject in (*SUBJECTS, "pooled"):
        subset = [r for r in rows if subject == "pooled" or r["subject"] == subject]
        truth = [r["cue"] for r in subset]
        check(set(truth) == set(DIGITS), "Missing evaluation class")
        result[subject] = {}
        for method in METHODS:
            output = [r[method] for r in subset]
            cm = confusion_matrix(truth, output, labels=DIGITS)
            recall = cm.diagonal() / cm.sum(axis=1)
            result[subject][method] = dict(
                n=len(output), correct=int(cm.trace()), balanced_accuracy=float(recall.mean()),
                macro_f1=float(f1_score(truth, output, average="macro", zero_division=0)),
                support=dict(zip(DIGITS, cm.sum(axis=1).tolist())),
                recall=dict(zip(DIGITS, recall.tolist())), confusion=cm.tolist())
    return result


def write_results(path, outputs, references):
    rows = []
    for prediction, label in zip(outputs, references, strict=True):
        check(prediction["trial_id"] == label["trial_id"], "Pair mismatch")
        rows.append(dict(subject=prediction["subject"], run=prediction["run"], trial_id=prediction["trial_id"],
                         seq=prediction["seq"], available_s=prediction["time_s"], cue=label["cue"],
                         **prediction["predictions"], **{m+"_score": v for m, v in prediction["confidence"].items()}))
    metrics = score(rows)
    path.mkdir(exist_ok=False, parents=True)
    for name, records in (("predictions", outputs), ("reference", references)):
        with (path / (name + ".jsonl")).open("x", encoding="utf-8") as stream:
            for entry in records:
                stream.write(json.dumps(entry, allow_nan=False) + "\n")
    with (path / "comparison.csv").open("x", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=rows[0].keys())
        writer.writeheader()
        writer.writerows(rows)
    save(path / "scores.json", dict(classes=DIGITS, rows="cue", columns="prediction", **metrics))
    for name, report in metrics["pooled"].items():
        print(path.name, name, report["correct"], "/", report["n"],
              "BA", round(report["balanced_accuracy"], 4), "macro F1", round(report["macro_f1"], 4))
    return metrics


def process(root, out, run, frozen=None):
    outputs, references, files, trained = [], [], {}, {}
    start = TRAIN if run == 1 else 0
    for subject in SUBJECTS:
        x, y, onsets, hashes = read(root, subject, run)
        sha = hashes[next(k for k in hashes if k.endswith(".edf"))]
        check(sha not in files.values() and (not frozen or sha not in frozen["sources"].values()),
              "Duplicate EDF source")
        files.update(hashes)
        if run == 1:
            trained[subject] = {m: train(x[m], y) for m in METHODS}
            models = trained[subject]
        else:
            models = frozen["models"][subject]
        predicted = decisions(models, x, subject, run, onsets, start)
        outputs.extend(predicted)
        references.extend(dict(subject=subject, run=run, trial_id=p["trial_id"], seq=p["seq"],
                               time_s=p["time_s"], cue=DIGITS[label], cue_sample=int(sample))
                          for p, label, sample in zip(predicted, y[start:], onsets[start:], strict=True))
    metrics = write_results(out / ("validation" if run == 1 else "test"), outputs, references)
    return metrics["pooled"], files, trained


def lock(root, out):
    check(not out.exists() or not any(out.iterdir()), "Choose an empty output directory")
    meta = load(root / "dataset_description.json")
    check(meta["DatasetDOI"] == "doi:" + DOI and meta["License"] == "CC0", "Dataset snapshot mismatch")
    save(out/"protocol.json", PROTOCOL)
    scores, sources, models = process(root, out, 1)
    chosen = max(METHODS, key=lambda m: scores[m]["balanced_accuracy"])
    save(out/"frozen.json", dict(sources=sources, models=models, chosen=chosen))
    artifacts = ["protocol.json", "frozen.json", "validation/scores.json"]
    save(out/"lock.json", dict(script=digest(Path(__file__)),
                               files={k: digest(out/k) for k in artifacts}))
    print("Selected", chosen)


def evaluate(root, out):
    check(not (out/"test").exists(), "Refusing to replace held-out results")
    record = load(out/"lock.json")
    check(record["script"] == digest(Path(__file__))
          and set(record["files"]) == {"protocol.json", "frozen.json", "validation/scores.json"}
          and all(digest(out/k) == v for k, v in record["files"].items()), "Invalid model lock")
    frozen = load(out/"frozen.json")
    check(all(digest(root/k) == v for k, v in frozen["sources"].items()), "Development source changed")
    scores, files, _ = process(root, out, 2, frozen)
    save(out/"test"/"audit.json", dict(lock=digest(out/"lock.json"), sources=files, chosen=frozen["chosen"],
                                       selected_results=scores[frozen["chosen"]]))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=["lock", "evaluate"])
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        (lock if args.stage == "lock" else evaluate)(args.data / "ds008446", args.out)
