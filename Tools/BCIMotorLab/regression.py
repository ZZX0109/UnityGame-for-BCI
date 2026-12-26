"""Run all Python suites via their supported entry points and isolated fixtures."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[2]
G2 = ROOT/"Tools/InspireG2"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def fixture(directory, n):
    """Temporary doubles for the *packaging* contract, never a research replay."""
    base = directory/f"run{n}"
    (base/"export/PRED").mkdir(parents=True)
    (base/"experiment").mkdir()
    session = f"TEST_ONLY_{n}"
    raw_hash = digest(session.encode())
    records = ["group,run,model,trial,available_s,prediction,score"]
    receipts, decisions = [], []
    timeline = ["R2_INTENT,0,PRED"]
    for i in range(18):
        trial = f"{n:03}-{i+1:03}"
        t = 1000+i*3000
        cmd = "OPEN" if i % 2 == 0 else "REST"
        records.append(f"historical,{n},tangent,{trial},{t//1000},{cmd},0.75")
        decisions.append(dict(seq=i, trial=trial, command=cmd, playback_ms=t, available_s=t//1000))
        receipts.append(dict(session=session, trial=trial, sample=t//1000*512, command=cmd,
                             score=.75, seq=i+1, accepted=True, source="PRED", side="right",
                             origin="historical", test_only=True))
    for t in range(0, 55100+1, 100):
        cmd = ("STOP" if t == 55100 else
               "OPEN" if 1000 <= t < 52000 and (t-1000) % 6000 < 2000 else "REST")
        timeline.append(f"{t//100},{t},{cmd}")
    predictions = ("\n".join(records)+"\n").encode()
    summary = json.dumps(dict(test_only=True, sha256={f"MI-{n}": raw_hash},
                              predictions_sha256=digest(predictions))).encode()
    meta = dict(test_only=True, subject="S02", session="MI", run=str(n), source="PRED", group="historical",
                origin="public_historical_replay", value_kind="estimated", virtual_only=True,
                side="right", trials=18, heartbeat_ms=100, display_hold_ms=2000, build="b05-v1",
                model="tangent", sample_hz=512, reject_below=.6, decisions=decisions,
                summary_sha256=digest(summary), predictions_sha256=digest(predictions),
                source_sha256=raw_hash)
    proof = dict(test_only=True, session=session, status="PASS", speed="1x", unity_matches=18,
                 export_matches=18, decisions=18, rejections=0)
    (base/"experiment/summary.json").write_bytes(summary)
    (base/"experiment/predictions.csv").write_bytes(predictions)
    (base/"export/provenance.json").write_text(json.dumps(meta))
    (base/"export/PRED/PourMilk.csv").write_text("\n".join(timeline)+"\n")
    (base/"unity.jsonl").write_text("\n".join(map(json.dumps, receipts)))
    (base/"reconcile.json").write_text(json.dumps(proof))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--urdf", type=Path, default=ROOT/"Library/RH5DG2-source/right.urdf")
    parser.add_argument("--history-root", type=Path, help="local verified run9/run10 instead of doubles")
    args = parser.parse_args()
    failures = []

    def run(*items):
        print("Running", *items, flush=True)
        if subprocess.run([sys.executable, "-B", *items], cwd=ROOT).returncode:
            failures.append(str(items[0]))

    with tempfile.TemporaryDirectory() as tmp:
        tmp = Path(tmp)
        run("-m", "pytest", "-q", "--ignore=Tools/InspireG2", "--ignore=Tools/R2/test_stage_sdk_history.py")
        shutil.unpack_archive(G2/"EvidenceR6/recordings.zip", tmp/"adaptive")
        for name, path in (("adaptive", tmp/"adaptive"), ("carry", G2/"EvidenceR3/motion.csv"),
                           ("sequence", G2/"EvidenceR6/sequence.csv"),
                           ("dexterity", G2/"EvidenceR6/dexterity.csv")):
            run(G2/f"test_{name}.py", path)
        if args.urdf.exists():
            run(G2/"test_strict.py", G2/"EvidenceR2/ab.csv", args.urdf.resolve())
        else:
            print("SKIP strict (12) – supply the pinned right.urdf with --urdf")
        if not args.history_root:
            print("TEST ONLY – using temporary history packaging doubles", flush=True)
            for n in (9, 10):
                fixture(tmp, n)
        run("Tools/R2/test_stage_sdk_history.py", (args.history_root or tmp).resolve())
    if failures:
        raise SystemExit("Failed suites: "+str(failures))


if __name__ == "__main__":
    main()
