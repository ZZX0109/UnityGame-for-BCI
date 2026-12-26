"""BNCI 001-2017 GDF reader. See tables 1 and 2 of the authors' data description."""
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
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
