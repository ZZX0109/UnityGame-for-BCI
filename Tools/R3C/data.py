"""Read-only adapter for the fixed R3A Ofner cache and frozen score bank."""
from pathlib import Path
import hashlib
import json

import numpy as np

from Tools.R3A import direction_eval as ev
from Tools.R3A import pair_eval as pe
from Tools.R3A import pair_fit as fit
from Tools.R3A import pair_models as models
from Tools.R3A import pair_policy as legacy
from Tools.R3A import pair_reference as reference
from Tools.R3A import pair_timing as timing
from Tools.R3A import personal as personal
from Tools.R3A.contract import obj, sha
from Tools.R3A.diagnose import verify
from Tools.R3A.experiment import TEST, TRAIN, VAL

from .state_machine import LABELS

PEOPLE = tuple(range(1, 16))
BASE_SHA256 = "b85b5a7444626b720f655940af14c8d78920bcfc"


def check_frozen_root(root):
    root = Path(root)
    protocol_path = root / "locked" / "protocol.json"
    protocol = obj(protocol_path)
    verify(protocol["code"] == pe.sources(), "R3A source differs from frozen protocol")
    verify(protocol["margins"] == sha(root / "margin.json"), "margin manifest mismatch")
    verify(protocol["validation"] == sha(root / "ref-7.json"), "validation manifest mismatch")
    verify(protocol["train"] == list(TRAIN) and protocol["val"] == list(VAL)
           and protocol["test"] == list(TEST), "split changed")
    return protocol


def _references(root, subject, split, cue, stream, run_index):
    split_tag = split[0]
    manifest = obj(root / f"ref-{split_tag}.json")
    path = root / f"ref{subject}-{split_tag}.npz"
    verify(sha(path) == manifest[str(subject)], "reference scores changed")
    with np.load(path, allow_pickle=False) as saved:
        for name, table in (("cue", cue), ("stream", stream)):
            table["aligned"] = saved[f"{name}{run_index}"]
            for key in ("svm", "spatial", "tangent"):
                table[f"old_{key}"] = saved[f"{key}_{name}{run_index}"]


def load_split(root, split, subjects=PEOPLE):
    """Return full-run records; raw model scores are kept separate from labels."""
    root = Path(root)
    check_frozen_root(root)
    verify(split in (VAL, TEST) and tuple(subjects) == PEOPLE,
           "the frozen paired evaluation requires all S01-S15 in order")
    (single, continuous), _ = fit.models(root)
    donors = models.templates(root) if split == TEST else None
    records = []
    seen = set()
    for subject in subjects:
        runs = list(models.read(root, subject, split))
        if split == VAL:
            base_path = root / f"base{subject}.npz"
            margin = obj(root / "margin.json")
            verify(sha(base_path) == margin["files"][str(subject)], "OOF file changed")
            with np.load(base_path, allow_pickle=False) as base:
                raw_cue, raw_stream = base["cval"], base["zval"]
        else:
            train = list(models.read(root, subject, TRAIN))
            raw_cue, raw_stream = models.outputs(
                train, runs, models.Donor(donors, subject))
        cue_tables, stream_tables = single.predict(raw_cue), continuous.predict(raw_stream)
        offset = 0
        for index, run in enumerate(runs):
            digest = str(run["digest"])
            verify(digest not in seen, "duplicate recording")
            seen.add(digest)
            end = offset + len(run["grid"])
            cue = {key: value[index * 18:index * 18 + 18]
                   for key, value in cue_tables.items()}
            stream = {key: value[offset:end] for key, value in stream_tables.items()}
            _references(root, subject, split, cue, stream, index)
            trials = [personal.old.gdf.Trial(str(identity), int(at), LABELS[int(y)])
                      for identity, at, y in zip(run["ids"], run["cue"], run["y"], strict=True)]
            verify(np.all(np.diff(run["grid"]) == personal.HOP), "interrupted trace")
            records.append({
                "subject": subject,
                "run": split[index],
                "trials": trials,
                "y": run["y"].astype(int),
                "grid": run["grid"].astype(int),
                "cue": cue,
                "stream": stream,
                "cue_raw": raw_cue[index * 18:index * 18 + 18],
                "stream_raw": raw_stream[offset:end],
                "source_sha256": digest,
            })
            offset = end
        verify(offset == len(raw_stream), "grid mismatch")
    # Same fixed late-window comparators as R3A, fit only on R01-06.
    # The legacy augmenter expects tuples; dictionaries share the same tables.
    timing.augment(root, [(r["subject"], None, r["cue"], r["grid"], r["stream"])
                          for r in records], split)
    return records


def load_oof(root, subjects=PEOPLE):
    """Load run-held-out R01-06 predictions, never R07-10 labels or scores."""
    root = Path(root)
    check_frozen_root(root)
    margin = obj(root / "margin.json")
    result = {}
    for subject in subjects:
        path = root / f"base{subject}.npz"
        verify(sha(path) == margin["files"][str(subject)], "OOF file changed")
        with np.load(path, allow_pickle=False) as data:
            result[subject] = {key: data[key].copy() for key in ("c", "z", "y")}
    return result


def expected_summary(root, split):
    return obj(Path(root) / ("locked" if split == VAL else "test") / "summary.json")


def data_fingerprint(root):
    root = Path(root)
    digest = hashlib.sha256()
    for name in ("margin.json", "ref-7.json", "ref-9.json", "locked/protocol.json"):
        digest.update(name.encode("utf8"))
        digest.update(sha(root / name).encode("ascii"))
    return digest.hexdigest()


def trial_dicts(record):
    return [{"sample": trial.sample, "actual": trial.action, "trial": trial.trial_id}
            for trial in record["trials"]]
