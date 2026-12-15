"""One fixed S02 MI comparison. Only R01–06 fit models, R07–08 measure validation performance."""
import argparse
import csv
import hashlib
from pathlib import Path
import platform
import sys

import mne
from mne.decoding import CSP
import numpy as np
import scipy
from scipy.signal import butter, sosfilt
import sklearn
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ofner
from ofner_gdf import ACTIONS, EEG, FS, cue_events, extract
from score import classification


TRAIN = (1, 2, 3, 4, 5, 6)
VALIDATION = (7, 8)
BANDS = ((8, 13), (13, 20), (20, 30))
IDENTITY = dict(dataset="Ofner2017", subject="S02", session="MI")
LABELS = ofner.CLASSES
SEED = 42


def source_paths(directory):
    """Explicit allowlist. No directory scan or access to the published test files."""
    return {r: directory / f"motorimagination_subject2_run{r}.gdf" for r in TRAIN + VALIDATION}


def filter_bank(eeg, trials, usable):
    """Reset all causal filters once per run. Use the identical baseline trial boundaries."""
    if eeg.shape[0] != len(EEG):
        raise ValueError("The filter bank takes 61 EEG channels only")
    signal = eeg[:, :usable]
    signal = signal - signal.mean(axis=0, keepdims=True)
    bands = []
    for lo, hi in BANDS:
        sos = butter(4, [lo, hi], btype="bandpass", output="sos", fs=FS)
        filtered = sosfilt(sos, signal, axis=1)
        windows = np.stack([filtered[:, t.sample + FS // 2:t.sample + 5 * FS // 2] for t in trials])
        if windows.shape != (len(trials), len(EEG), 2 * FS) or not np.isfinite(windows).all():
            raise ValueError("Invalid filter bank window")
        bands.append(windows)
    return bands


def read_batches(directory):
    baseline, bank, sources = {}, {}, []
    for run, path in source_paths(directory).items():
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        if any(row["sha256"] == digest for row in sources):
            raise ValueError(f"R{run:02}: repeated recording")
        audit = dict(run=run, file=path.name, sha256=digest)
        with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
            # Pass only EEG channels to the shared name/rate audit and baseline.
            data = raw.get_data(picks=list(range(len(EEG))))
            events = cue_events(raw, set(raw.annotations.description))
            baseline[run] = extract(raw.ch_names[:len(EEG)], data, raw.info["sfreq"], events, run, audit)
        bank[run] = filter_bank(data, baseline[run].trials, audit["usable_prefix_samples"])
        sources.append(audit)
        print(f"R{run:02}", audit["accepted"], flush=True)
    return baseline, bank, sources


def fit_bank(epochs, bank):
    labels = np.array([LABELS.index(t.action) for r in TRAIN for t in epochs[r].trials])
    if set(labels) != set(range(len(LABELS))):
        raise ValueError("All three training actions are required")
    filters, powers = [], []
    with mne.use_log_level("ERROR"):
        for i in range(len(BANDS)):
            x = np.concatenate([bank[r][i] for r in TRAIN])
            csp = CSP(n_components=6, reg="ledoit_wolf", log=True, norm_trace=False)
            powers.append(csp.fit_transform(x, labels))
            filters.append(csp)
    model = make_pipeline(
        StandardScaler(),
        LinearDiscriminantAnalysis(solver="lsqr", shrinkage="auto", priors=[1 / 3] * 3),
    )
    model.fit(np.concatenate(powers, axis=1), labels)
    return filters, model


def infer_bank(fitted, bank_windows):
    filters, model = fitted
    features = [csp.transform(x) for csp, x in zip(filters, bank_windows, strict=True)]
    return ofner.infer(model, np.concatenate(features, axis=1))[0]


def compare(epochs, bank):
    np.random.seed(SEED)
    baseline, counts = ofner.fit(epochs, TRAIN)
    candidate = fit_bank(epochs, bank)
    rows = []
    for run in VALIDATION:
        batch = epochs[run]
        base_decisions = ofner.infer(baseline, batch.windows)[0]
        candidate_decisions = infer_bank(candidate, bank[run])
        for trial, base, proposed in zip(batch.trials, base_decisions, candidate_decisions, strict=True):
            rows.append(dict(run=run, trial_id=trial.trial_id, cue_s=trial.sample / FS,
                             available_s=trial.sample / FS + 2.5, cue=trial.action,
                             baseline=base[0], baseline_score=base[1],
                             bank=proposed[0], bank_score=proposed[1]))
    return rows, dict(zip(LABELS, counts.tolist()))


def summarize(rows):
    metrics = {}
    for group, subset in [("pooled", rows)] + [
            (f"R{run:02}", [row for row in rows if row["run"] == run]) for run in VALIDATION]:
        expected = [row["cue"] for row in subset]
        if set(expected) != set(LABELS):
            raise ValueError(f"{group} must cover all three validation cues")
        metrics[group] = {name: classification(expected, [r[name] for r in subset], LABELS)
                          for name in ("baseline", "bank")}
    return metrics


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", required=True, type=Path, help="Directory containing S02 MI GDF files")
    parser.add_argument("--out", required=True, type=Path, help="Fresh investigation output directory")
    args = parser.parse_args(argv)
    out = args.out
    if out.exists() and any(out.iterdir()):
        raise ValueError("Choose an empty output directory to preserve earlier evidence")
    if ACTIONS != {1540: "CLOSE", 1541: "OPEN", 1542: "REST"}:
        raise ValueError("Unexpected mapping of Ofner GDF cue codes")
    plan = dict(**IDENTITY, train=TRAIN, validation=VALIDATION, seed=SEED, event_map=ACTIONS,
                experiment="Single validation comparison after prior test results became known",
                scope="Validation only. No model selection on R09/R10 or independent improvement claim.",
                reference="task cue", channel_names=EEG, window_s=[0.5, 2.5],
                rate_hz=FS, preprocessing="per-run CAR, order-4 causal Butterworth SOS",
                baseline_bands_hz=[[8, 30]], candidate_bands_hz=BANDS,
                transformation="6 Ledoit-Wolf log CSP components per band, train-only standardization",
                classifier="lsqr LDA, automatic shrinkage, uniform priors, no rejection",
                matrix="Rows are intended actions. Columns are predictions. See classes for order.",
                versions=dict(python=platform.python_version(), mne=mne.__version__, numpy=np.__version__,
                              sklearn=sklearn.__version__, scipy=scipy.__version__),
                attribution=ofner.ATTRIBUTION)
    ofner.write_json(out / "plan.json", plan)
    with threadpool_limits(limits=1):
        epochs, bank, sources = read_batches(args.data)
        ofner.write_json(out / "sources.json", sources)
        rows, counts = compare(epochs, bank)
    results = summarize(rows)
    ofner.write_json(out / "metrics.json", dict(training_counts=counts, validation=results))
    with (out / "validation.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    for group, comparisons in results.items():
        for name, result in comparisons.items():
            print(group, name, f"n={result['n']} BA={result['balanced_accuracy']:.4f} "
                  f"macro-F1={result['macro_f1']:.4f} CLOSE={result['recall']['CLOSE']:.4f} "
                  f"REST false activation={result['rest_false_activation_rate']:.4f}",
                  result["classes"], result["confusion"])


if __name__ == "__main__":
    main()
