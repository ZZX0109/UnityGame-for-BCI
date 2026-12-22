"""Freeze source hashes before the single R09-10 historical regression."""
import csv
import json
from pathlib import Path
import subprocess

from Tools.R3A.contract import fresh, obj, sha, write_json
from Tools.R3A.experiment import TEST

from .data import PEOPLE, check_frozen_root, data_fingerprint, load_oof, load_split
from .direction import DirectionConfig
from .evaluate import score_records, verify_historical
from .metrics import paired_bootstrap
from .search import fit_direction
from .state_machine import LABELS, Policy


def source_hashes():
    here = Path(__file__).resolve().parent
    return {path.name: sha(path) for path in sorted(here.glob("*.py"))}


def current_commit():
    root = Path(__file__).resolve().parents[2]
    return subprocess.check_output(["git", "-C", str(root), "rev-parse", "HEAD"], text=True).strip()


def freeze(root, search_output, out, source_commit):
    root = Path(root)
    check_frozen_root(root)
    if source_commit != current_commit() or len(source_commit) != 40:
        raise ValueError("source commit must be the full current HEAD; commit reviewed code before freezing")
    selection = obj(Path(search_output) / "selection.json")
    if selection["test_opened"] is not False:
        raise ValueError("invalid validation selection")
    lock = dict(selection)
    lock.update({
        "stage": "frozen_retest",
        "source_commit": source_commit,
        "r3c_sources": source_hashes(),
        "r3a_protocol_sha256": sha(root / "locked" / "protocol.json"),
        "data_fingerprint": data_fingerprint(root),
        "test_opened": False,
    })
    out = fresh(out)
    write_json(out / "frozen.json", lock)
    return lock


def _check_lock(root, lock):
    check_frozen_root(root)
    if lock["stage"] != "frozen_retest" or lock["r3c_sources"] != source_hashes():
        raise ValueError("R3C source differs from frozen lock")
    if lock["data_fingerprint"] != data_fingerprint(root):
        raise ValueError("frozen input data differ")
    if lock["test_opened"] is not False:
        raise ValueError("test was already marked opened")


def _csv(path, rows):
    if not rows:
        raise ValueError("no rows")
    fields = list(dict.fromkeys(key for row in rows for key in row))
    with path.open("w", encoding="utf8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


def _subject_bootstrap(per_subject, method, reference, group, key):
    return paired_bootstrap(
        {s: per_subject[reference][s][group][key] for s in PEOPLE},
        {s: per_subject[method][s][group][key] for s in PEOPLE})


def _preview_rows(method, trials, streams):
    rows = []
    for index, row in enumerate(trials):
        reference = f"{row['source_sha256']}:{row['run']}:{row['trial']}"
        rows.append({
            "v": "r3/1", "kind": "decision", "preview_only": True,
            "session": f"S{row['subject']:02}", "trial": str(row["trial"]),
            "stream": "eeg", "seq": index, "t_us": int(row["sample"] * 1e6 // 512),
            "clock": "ofner_sample_512hz", "raw_time": int(row["sample"]),
            "raw_unit": "sample", "raw_clock": "ofner_sample_512hz",
            "alignment": "sample_right_edge", "source": "replay", "nature": "estimated",
            "hand": "none", "assist": "none", "valid": True, "ref": reference,
            "decision_id": f"R3C-{method}-cue-{index:06d}",
            "command": LABELS[row["command"]], "score": row["movement"],
            "direction_score": row["open_given_motion"], "reject_reason": row["reject_reason"],
            "model": f"R3C.{method}", "input_sha256": row["source_sha256"],
            "missing": ["gaze", "hand_motion"],
        })
    return rows


def retest(root, lock_path, out):
    root = Path(root)
    lock = obj(lock_path)
    _check_lock(root, lock)
    records = load_split(root, TEST)
    verify_historical(records, TEST, root)
    cue_models = stream_models = None
    if lock["direction_config"]:
        oof = load_oof(root)
        config = DirectionConfig(**lock["direction_config"])
        cue_models, stream_models = fit_direction(oof, records, config, {})
    policy = Policy(**lock["continuous_policy"]) if lock["continuous_policy"] else None
    methods = ["original", "upstream"]
    if lock["direction_config"]:
        methods.extend(["original_direction", "direction"])
    if lock["continuous_policy"]:
        methods.extend(["original_detection", "detection", "detection_single"])
        if lock["direction_config"]:
            methods.append("both")
    # The selected primary is always included, including the no-improvement fallback.
    if lock["primary_method"] not in methods:
        methods.append(lock["primary_method"])

    summary, per_subject, all_trials, all_segments, preview = {}, {}, [], [], []
    for method in methods:
        kwargs = {"policy": policy, "cue_models": cue_models, "stream_models": stream_models}
        result, trials, segments = score_records(records, method, **kwargs)
        summary[method] = result
        per_subject[method] = {}
        for subject in PEOPLE:
            subset = [r for r in records if r["subject"] == subject]
            per_subject[method][subject] = score_records(subset, method, **kwargs)[0]
        all_trials.extend(dict(row, method=method) for row in trials)
        all_segments.extend(dict(row, method=method) for row in segments)
        preview.extend(_preview_rows(method, trials, segments))
        print("retest", method, json.dumps(result, ensure_ascii=False), flush=True)

    primary = lock["primary_method"]
    comparisons = {}
    for reference in ("original", "upstream"):
        for group, keys in (("cue", ("correct", "direct_correct", "open_correct", "close_correct",
                                      "cross", "rest_active")),
                            ("trace", ("rest_entries", "rest_affected", "rest_active_s",
                                       "open_hit", "close_hit", "correct_start", "opposite", "clean"))):
            for key in keys:
                name = f"{primary}_vs_{reference}.{group}.{key}"
                comparisons[name] = _subject_bootstrap(per_subject, primary, reference, group, key)

    out = fresh(out)
    write_json(out / "summary.json", summary)
    write_json(out / "by-subject.json", per_subject)
    write_json(out / "intervals.json", comparisons)
    _csv(out / "trials.csv", all_trials)
    _csv(out / "segments.csv", all_segments)
    with (out / "decisions.ndjson").open("w", encoding="utf8", newline="\n") as handle:
        for row in preview:
            print(json.dumps(row, ensure_ascii=False, allow_nan=False), file=handle)
    write_json(out / "audit.json", {
        "lock_sha256": sha(lock_path), "source_commit": lock["source_commit"],
        "base_commit": lock["base_commit"], "split": list(TEST),
        "records": len(records), "cued_per_method": 540, "segments_per_method": 540,
        "history_not_blind": True, "preview_only": True,
        "outputs": {p.name: sha(p) for p in out.iterdir() if p.is_file()},
    })
    return summary
