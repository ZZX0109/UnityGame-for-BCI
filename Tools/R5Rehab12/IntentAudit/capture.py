"""Collect M12 controller evidence. This layer never gets evaluation labels."""
from pathlib import Path
import hashlib
import json
import os
import subprocess
import sys

for var in ("OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS", "OMP_NUM_THREADS", "DOTNET_PROCESSOR_COUNT"):
    os.environ[var] = "1"

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
BASE = "6ea9d9c15159f5a31e2293ee98b31d41cf0d4dbb"
R4 = "c0df6f24f4b0a9e9574c9973389dc5d15b23fec6"
REFERENCE = ROOT / "Docs/R5Rehab12/IntentLab/summary.json"
LAB = HERE.parent / "IntentLab"
# Pin the experiment, not just the random seeds. Normalize checkout line endings.
PINS = {
    REFERENCE: "2b2b426a0e94611abdf62850ef8aba1777616b51ec183baf9d9dfd693d6c87b0",
    LAB / "signals.py": "6709c4da326e9b7e7469ffc3f0b64c6a48f6ecfcb51d49c7a775941b46598b4d",
    LAB / "evaluate.py": "eacf78d36750c35f9aa264c4cc5a4cd76bcb5453c650537ba66b9601c3f5dcdc",
    LAB / "Bench.cs.in": "baa64232340d7dcd7da3ace6db697e7bc45f7118fe658ac4b868e291323fdcd8",
    HERE.parent / "motor.py": "daf97e56feba653b9331f8f1e7449ef99825e9899c0d1294c361873255d95b3c",
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(path):
    return hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest()


def stage(repository, work):
    for path, signature in PINS.items():
        require(digest(path) == signature, f"R5.1 reference drift: {path}")
    reference = json.loads(REFERENCE.read_text(encoding="utf-8"))
    sys.path.insert(0, str(LAB))
    import evaluate
    require(evaluate.motor.REV == R4 == reference["r4"], "R4 revision changed")
    evaluate.stage(repository, work)
    for name, signature in reference["core_sha256"].items():
        require(digest(work / name) == signature, f"R5.1 controller drift: {name}")
    # Replace only the temporary experiment entry point. Lab, Imagery and R4 are unchanged.
    (work / "Bench.cs").write_bytes((HERE / "Trace.cs.in").read_bytes())
    return reference


def generate(work):
    from r4 import decoder
    import evaluate
    import signals

    model = decoder.train_sim()
    for subject in range(5000, 5048):
        x, valid, _ = signals.stream(subject, duration_test="grip")
        # Same 3.0–9.2 s crop, same R4 1 s trailing window and original uncalibrated scores.
        rows, _ = signals.decode(model, x[750:2300], valid[750:2300], 1., f"D{subject}")
        require(len(rows) == 64 and rows[-1]["command"] == "STOP", "source length")
        require(all(not {"target", "truth", "label", "cue", "joints"}.intersection(p) for p in rows),
                "evaluation label in packet")
        evaluate.write_stream(work / f"{subject}.jsonl", rows)


def execute(work):
    subprocess.run(["dotnet", "build", "--nologo", "-v:q"], cwd=work, check=True, stdout=sys.stderr)
    output = subprocess.check_output(["dotnet", "bin/Debug/net8.0/Bench.dll"], cwd=work, text=True)
    return [json.loads(line) for line in output.splitlines()]
