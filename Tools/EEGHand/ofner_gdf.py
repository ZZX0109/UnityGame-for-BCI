"""BNCI 001-2017 GDF reader. See tables 1 and 2 of the authors' data description."""
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
import hashlib
import re

import mne
import numpy as np
from scipy.signal import butter, sosfilt


FS = 512
ACTIONS = {1540: "CLOSE", 1541: "OPEN", 1542: "REST"}
EEG = """F3 F1 Fz F2 F4 FFC5h FFC3h FFC1h FFC2h FFC4h FFC6h FC5 FC3 FC1 FCz FC2 FC4 FC6
FTT7h FCC5h FCC3h FCC1h FCC2h FCC4h FCC6h FTT8h C5 C3 C1 Cz C2 C4 C6 TTP7h
CCP5h CCP3h CCP1h CCP2h CCP4h CCP6h TTP8h CP5 CP3 CP1 CPz CP2 CP4 CP6 CPP5h
CPP3h CPP1h CPP2h CPP4h CPP6h P3 P1 Pz P2 P4 PPO1h PPO2h""".split()
FILENAME = re.compile(r"motor(execution|imagination)_subject(\d+)_run(\d+)\.gdf", re.I)
SESSION = {"execution": "ME", "imagination": "MI"}
DESCRIPTION = "https://lampz.tugraz.at/~bci/database/001-2017/dataset_description.pdf"


@dataclass(frozen=True)
class Trial:
    trial_id: str
    sample: int
    action: str


@dataclass
class Epochs:
    windows: np.ndarray
    trials: list[Trial]


def discover(data: Path, subject: int, session: str) -> dict[int, Path]:
    files = {}
    for path in [data] if data.is_file() else data.rglob("*.[gG][dD][fF]"):
        match = FILENAME.fullmatch(path.name)
        if not match or SESSION[match[1].lower()] != session or int(match[2]) != subject:
            continue
        n = int(match[3])
        if n in files or not 1 <= n <= 10:
            raise ValueError(f"Duplicate or invalid run {n}: {path} (previous {files.get(n)})")
        files[n] = path
    if not files:
        raise ValueError(f"No matching Ofner GDF files in {data} for S{subject:02} {session}")
    return dict(sorted(files.items()))


def channel_audit(names, data, sfreq=FS, auxiliary=None):
    channels = []
    signals = list(data) + ([] if auxiliary is None else list(auxiliary))
    for i, (name, signal) in enumerate(zip(names, signals, strict=True)):
        group = "EEG" if i < 61 else "EOG" if i < 64 else "glove" if i < 83 else "exoskeleton" if i < 96 else "other"
        finite = signal[np.isfinite(signal)]
        flags = []
        if not finite.size:
            flags.append("empty")
        elif np.ptp(finite) == 0:
            flags.append("constant")
        if finite.size != signal.size:
            flags.append("nonfinite")
        if not name.strip("- ") or re.search(r"dummy|placeholder|unused", name, re.I):
            flags.append("placeholder")
        if i < 61 and name.strip().casefold() != EEG[i].casefold():
            flags.append(f"expected {EEG[i]}")
        row = dict(index=i + 1, name=name, group=group, flags=flags,
                   sampling_hz=sfreq if i < len(data) else 64,
                   samples=signal.size, nonfinite_samples=int(signal.size - finite.size),
                   excluded_reason=f"non-EEG ({group})" if i >= 61 else None)
        if i >= 64 and finite.size:
            indices = np.flatnonzero(np.isfinite(signal))
            low, high = float(finite.min()), float(finite.max())
            row.update(minimum=low, maximum=high,
                       invalid_leading=int(indices[0]), invalid_trailing=int(signal.size-1-indices[-1]),
                       invalid_interior=int(indices[-1] - indices[0] + 1 - finite.size),
                       observed_extrema_fraction=float(np.mean((finite == low) | (finite == high))))
            if group == "glove" and i < 78:
                # These are checks of sample values at the nominal 0/1 limits.
                # They do not establish hardware clipping or anatomical range.
                row.update(at_zero_or_one_fraction=float(np.mean((finite == 0) | (finite == 1))),
                           outside_zero_one_fraction=float(np.mean((finite < 0) | (finite > 1))))
        channels.append(row)
    return channels


def cue_events(raw, counts):
    # MNE's automatic event numbering would silently change the GDF class codes.
    event_id = {}
    for description in counts:
        try:
            code = int(description, 16 if description.lower().startswith("0x") else 10)
        except ValueError:
            continue
        if 1536 <= code <= 1542:
            event_id[description] = code
    if not event_id:
        return []
    events, _ = mne.events_from_annotations(raw, event_id=event_id, verbose="ERROR")
    return [(int(sample - raw.first_samp), int(code)) for sample, _, code in events]


def cut_run(eeg, events, run, audit, decode=True):
    """Preserve original trial ordinals, including cues for other movements."""
    counts = Counter(code for _, code in events)
    audit.update(cue_count=len(events), cue_counts=dict(counts),
                 excluded_other_movements=sum(counts[c] for c in range(1536, 1540)),
                 missing_cues_vs_42=max(0, 42 - len(events)),
                 selected={name: counts[code] for code, name in ACTIONS.items()},
                 exclusions=[])
    missing = [action for code, action in ACTIONS.items() if not counts[code]]
    if missing:
        raise ValueError(f"Missing cue classes {missing}. Check annotation_counts")
    if eeg.ndim != 2 or eeg.shape[0] != 61:
        raise ValueError("Expected 61 EEG channels")
    if any(b[0] <= a[0] for a, b in zip(events, events[1:])):
        raise ValueError("Duplicate or non-increasing cue sample")
    # A bad sample contaminates subsequent IIR state. Retain only the clean prefix.
    invalid = np.flatnonzero(~np.isfinite(eeg).all(axis=0))
    usable = int(invalid[0]) if invalid.size else eeg.shape[1]
    audit["usable_prefix_samples"] = usable
    audit["discarded_tail_samples"] = eeg.shape[1] - usable
    trials = []
    for index, (cue, code) in enumerate(events, 1):
        if code not in ACTIONS:
            continue
        trial = Trial(f"{run:03}-{index:03}", cue, ACTIONS[code])
        end = cue + 5 * FS // 2
        if cue < 0 or end > usable:
            reason = "window outside run" if cue < 0 or end > eeg.shape[1] else "invalid EEG filter history"
            audit["exclusions"].append(dict(trial_id=trial.trial_id, sample=cue, reason=reason))
            continue
        if trials and cue - trials[-1].sample < FS // 2:
            raise ValueError("Overlapping decision intervals")
        trials.append(trial)
    audit["accepted"] = dict(Counter(t.action for t in trials))
    audit["windows"] = [
        dict(trial_id=t.trial_id, cue_sample=t.sample,
             start_sample=t.sample + FS // 2, stop_sample_exclusive=t.sample + 5 * FS // 2)
        for t in trials
    ]
    if not trials:
        raise ValueError("No usable hand trials")
    if not decode:
        return None
    # One causal filter per full recording. Discard all state at the run boundary.
    data = eeg[:, :usable]
    data = data - data.mean(axis=0, keepdims=True)
    sos = butter(4, [8., 30.], fs=FS, btype="bandpass", output="sos")
    filtered = sosfilt(sos, data, axis=1)
    windows = np.stack([filtered[:, t.sample + FS // 2:t.sample + 5 * FS // 2] for t in trials])
    if not np.isfinite(windows).all():
        raise ValueError("Nonfinite filtered EEG window")
    return Epochs(windows, trials)


def native_signals(raw):
    """Keep auxiliary 64 Hz records separate from MNE's 512 Hz EEG.

    MNE upsamples all selected channels to the maximum rate. In an Ofner
    recording with NaN end padding an FFT upsample can turn a complete glove
    trace into NaNs. Use MNE for all EEG and events, and its parsed GDF header
    to access unresampled auxiliary samples only for quality reporting.
    """
    header = raw._raw_extras[0]
    if "n_samps" not in header and isinstance(raw, mne.io.RawArray):
        return raw.get_data(), None
    expected = [512] * 64 + [64] * 32
    if (list(header["n_samps"]) != expected or header["dtype_np"] != "<f8"
            or len(raw.ch_names) != 96 or raw.n_times != int(header["n_records"]) * FS
            or not np.all(header["cal"] == 1) or not np.all(header["offsets"] == 0)
            or not np.all(header["units"] == 1)):
        raise ValueError("Unexpected GDF layout or scaling. Inspect native auxiliary channels before decoding")
    records = np.memmap(raw.filenames[0], mode="r", dtype="<f8", offset=int(header["data_offset"]),
                        shape=(int(header["n_records"]), sum(expected)))
    aux = records[:, 64 * FS:].reshape(-1, 32, 64).transpose(1, 0, 2).reshape(32, -1).copy()
    return raw.get_data(picks=list(range(64))), aux


def read_run(path, run, audit, decode):
    audit.update(run=run, file=path.name)
    with path.open("rb") as stream:
        audit["sha256"] = hashlib.file_digest(stream, "sha256").hexdigest()
    with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
        counts = Counter(map(str, raw.annotations.description))
        print(path.name, "annotations", dict(counts), flush=True)
        audit.update(annotation_counts=dict(counts), sampling_hz=float(raw.info["sfreq"]),
                     first_samp=int(raw.first_samp), n_times=int(raw.n_times))
        data, aux = native_signals(raw)
        return extract(raw.ch_names, data, raw.info["sfreq"], cue_events(raw, counts),
                       run, audit, decode, auxiliary=aux)


def extract(names, data, sfreq, events, run, audit, decode=True, auxiliary=None):
    channels = channel_audit(names, data, sfreq, auxiliary)
    audit["channels"] = channels
    invalid = [c["name"] for c in channels[:61] if set(c["flags"]) - {"nonfinite"}]
    if len(channels) < 61 or invalid or sfreq != FS:
        raise ValueError(f"Expected 512 Hz and 61 ordered, non-flat EEG channels. Invalid {invalid}")
    return cut_run(data[:61], events, run, audit, decode)
