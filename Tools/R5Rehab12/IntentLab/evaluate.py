"""Recreate an isolated, pinned R4 runtime, then evaluate paired, synthetic-only inputs."""
import argparse
import hashlib
import importlib.metadata
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile

for var in ("OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS", "OMP_NUM_THREADS", "DOTNET_PROCESSOR_COUNT"):
    os.environ[var] = "1"

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
import motor  # Shared reference to pinned R4 commit and the existing external test fixture.


def stage(repository, work):
    def read(path):
        return subprocess.check_output(["git", "-C", repository, "show", motor.REV + ":" + path])

    folder = work / "r4"
    folder.mkdir()
    for name in ("__init__", "decoder", "protocol", "sources", "synthetic", "ofner_gdf"):
        (folder / (name + ".py")).write_bytes(read("Tools/BCIMotorLab/" + name + ".py"))
    sys.path.insert(0, str(work))
    (work / "MotorProtocol.cs").write_bytes(read(
        "Assets/VirtualHand/Experiments/InspireG2/Runtime/MotorProtocol.cs"))
    with tarfile.open(fileobj=io.BytesIO(read("Packages/com.neuralife.sdk-1.0.0.tgz"))) as archive:
        (work / "Protocol.cs").write_bytes(archive.extractfile("package/Runtime/Protocol.cs").read())
    for name in ("Lab.cs", "Imagery.cs"):
        (work / name).write_bytes((motor.CORE / name).read_bytes())
    (work / "Bench.cs").write_bytes((HERE / "Bench.cs.in").read_bytes())
    (work / "Bench.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
        '<TargetFramework>net8.0</TargetFramework><LangVersion>9</LangVersion>'
        '<UseSharedCompilation>false</UseSharedCompilation><TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
        '</PropertyGroup></Project>', encoding="utf-8")


def write_stream(path, rows):
    from r4 import protocol
    path.write_text("".join(protocol.encode(p) + "\n" for p in rows), encoding="utf-8")


def evaluate(work):
    import signals
    from r4 import decoder, protocol
    model = decoder.train_sim()
    temperature, n = signals.fit_temperature(model)
    print(f"R4 sim32 calibration, {n} decisions, T={temperature:.6f}", file=sys.stderr, flush=True)
    faults = signals.audit(model, temperature)
    continuous, failures, intervals = signals.continuous(model, temperature)
    print("Continuous held-out EEG:", {k: (v["correct"], v["idle_onsets"]) for k, v in continuous.items()},
          file=sys.stderr, flush=True)

    def save(subject, kind, policy, rows):
        write_stream(work / f"{subject}-{kind}-{policy}.jsonl", rows)
    signals.tasks(model, temperature, save)
    signals.duration_tasks(model, temperature, save)
    write_stream(work / "base.external", protocol.external(motor.fixture("external")))
    subprocess.run(["dotnet", "build", "--nologo", "-v:q"], cwd=work, check=True,
                   stdout=sys.stderr)
    rows = subprocess.check_output(["dotnet", "bin/Debug/net8.0/Bench.dll"], cwd=work, text=True)
    report = json.loads(rows)
    return dict(version=2, scope="synthetic_only", r4=motor.REV,
                core_sha256={f: hashlib.sha256((work / f).read_bytes()).hexdigest()
                             for f in ("Lab.cs", "Imagery.cs")},
                dependencies={p: importlib.metadata.version(p)
                              for p in ("numpy", "scipy", "scikit-learn", "mne")},
                train=list(signals.TRAIN), calibration=list(signals.CALIBRATION),
                holdout=list(signals.TEST), duration_holdout=list(signals.TIMING_TEST),
                calibration_n=n, temperature=round(temperature, 6), paired_intervals=intervals,
                faults=faults, continuous=continuous, subjects_with_idle_onsets=failures, **report)


def save_examples(work, destination):
    """Only synthetic packets with no scoring labels or model weights."""
    examples = [p for identity in (3000, 3008, 5000) for p in work.glob(f"{identity}-*.jsonl")]
    if len(examples) != 12:
        raise ValueError("missing generated examples")
    destination.mkdir(parents=True)
    for path in examples:
        shutil.copyfile(path, destination / path.name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("repository", type=Path, help="Git repository containing the R4 motor commit")
    parser.add_argument("--output", type=Path, help="write aggregate JSON after all checks pass")
    parser.add_argument("--verify", type=Path, help="also compare to a prior report")
    parser.add_argument("--samples", type=Path, help="new directory for synthetic motor/1 examples only")
    opt = parser.parse_args()
    if opt.samples and opt.samples.exists():
        parser.error("--samples must be a new directory")
    with tempfile.TemporaryDirectory(prefix="r5-intent-") as folder:
        work = Path(folder)
        stage(opt.repository, work)
        result = evaluate(work)
        from verify import validate
        validate(result)
        if opt.verify and result != json.loads(opt.verify.read_text(encoding="utf-8")):
            raise ValueError("Reference differs. Check dependencies, scope, source hashes and outcomes.")
        data = json.dumps(result, indent=2, allow_nan=False, sort_keys=True) + "\n"
        if opt.samples:
            save_examples(work, opt.samples)
        if opt.output:
            opt.output.write_text(data, encoding="utf-8")
        else:
            print(data, end="")
        print("PASS / synthetic only", file=sys.stderr)


if __name__ == "__main__":
    main()
