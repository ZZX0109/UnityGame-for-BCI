"""Export checked Elena display events only. Usage: python export_r3_history.py ROOT TICKS OUT BATCH HANDS_SHA

Requires the pinned Tools.R3A checkout on PYTHONPATH. Never uploads the snapshot.
"""
import csv
import json
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from Tools.R3A.exchange import verify
from Tools.R3A.contract import audit, sha


def export(root, ticks, out, batch, commit):
    if not re.fullmatch(r"B[a-zA-Z0-9_-]+", batch) or not re.fullmatch("[a-f0-9]{40}", commit):
        raise ValueError("batch or source commit")
    dest = out / batch
    partial = out / (batch + ".partial")
    if dest.exists() or partial.exists():
        raise FileExistsError(batch)
    events, trials = [], []
    with tempfile.TemporaryDirectory() as tmp:
        stage = Path(tmp)
        for run in ("R09", "R10"):
            shutil.copyfile(ticks / (run + ".ndjson"), stage / (run + ".ndjson"))
        subprocess.run([sys.executable, "-E", str(Path(__file__).with_name("s21_actions.py")),
                        str(root), str(stage)], check=True, stdout=subprocess.DEVNULL)
        with (stage / "causal.csv").open(encoding="utf-8-sig") as f:
            joined = list(csv.DictReader(f))
        for n, row in enumerate(joined, 1):
            trial = f"T{n:03d}"
            start = int(row["demo_ms"])
            common = dict(session=batch, trial=trial, hand="R", task="SDK-PRED",
                          assist="display_hold_fixed_wrist", scene="HandSyncLab",
                          object_id="ElenaCylinder", run=row["run"], source_trial=row["trial"])
            trials.append(dict(**common, source="replay", sample=int(row["sample"]),
                               command=row["command"], sdk_seq=int(row["sdkSeq"]),
                               peak_height_mm=float(row["peak_height"]),
                               invalid_geometry_ticks=int(row["geometry_invalid_ticks"]),
                               missing=["wrist", "gaze", "live_intent"]))
            # Store the first observed transition of each type, never infer a placement.
            times = [(0, "sdk_command", "sdk_command")]
            for original, name in [("contact","first_contact"), ("grip","stable_grip"),
                                   ("lifted","lift"), ("released","release"), ("dropped","drop")]:
                ms = row[original + "_ms"]
                if ms:
                    times.append((int(ms), original, name))
            for seq, (offset, original, name) in enumerate(sorted(times, key=lambda x:x[0])):
                t = start + offset
                events.append(dict(**common, v="r3/1", stream="elena", kind="event",
                                   name=name, original_name=original, valid=True, ref=None,
                                   command=row["command"], seq=seq, t_us=t*1000,
                                   clock=batch+"-"+row["run"], raw_clock="sim_tick_25ms",
                                   raw_time=t, raw_unit="ms", alignment="same_run_display_clock",
                                   tracking_quality="unavailable", source="replay", nature="estimated"))
    if len(trials) != 36 or audit(events):
        raise ValueError("incomplete or invalid display stream")
    partial.mkdir()
    file = partial / "events.ndjson"
    file.write_bytes(b"".join((json.dumps(r, allow_nan=False)+"\n").encode() for r in events))
    manifest = dict(schema="r3/1", producer="B", batch_id=batch, source_commit=commit,
                    input_batch_id=None, calibration_generation=None, trials=trials,
                    command="python export_r3_history.py ROOT TICKS OUT BATCH HANDS_SHA",
                    clock="40 Hz model ticks. SDK display 100 ms. No alignment to physiology.",
                    frame="event only, peak model object height in mm; no tracked pose",
                    files=[dict(path=file.name, records=len(events), bytes=file.stat().st_size,
                                sha256=sha(file))])
    (partial / "manifest.json").write_text(json.dumps(manifest, allow_nan=False), encoding="utf8")
    verify(partial, pending=True)
    if dest.exists():
        raise FileExistsError(batch)
    partial.rename(dest)
    print(batch, len(trials), len(events))


if __name__ == "__main__":
    export(*map(Path,sys.argv[1:4]), *sys.argv[4:])
