"""Verify the optional patch in a temporary copy and run its writers with .NET 8."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from probe_writers import BASE, REV, FILES
from entry import require
from street_pair import paired

PREFIX = "Assets/StreetCrossing/Scripts/"
PINS = {"Save/" + k: v for k, v in FILES.items()}
PINS.update({
    "Core/StreetGameManager.cs": "a17733f6407319389fdd1f6c9199e214fbb287a742e94852c52f8af93a5b5484",
    "Player/PedestrianPlayerController.cs": "15e8c59b3f966c77259e66d092a421cde8e107dc3e3e27ce30470a0b99a38480",
    "Save/StreetResearchRecorder.cs": "4aef2b3bbb9e1c0aaa25061621c3ac356a8d78e17f390c5cbfa79796322475ac",
})


def verify(tmp):
    for name, pin in PINS.items():
        raw = subprocess.check_output(["git", "show", f"{REV}:{PREFIX}{name}"], cwd=BASE)
        require(hashlib.sha256(raw).hexdigest() == pin)
        target = tmp / PREFIX / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(raw)
    patch = BASE / "street-instrumentation.patch"
    subprocess.run(["git", "apply", "--check", patch], cwd=tmp, check=True)
    subprocess.run(["git", "apply", patch], cwd=tmp, check=True)
    test = tmp / "probe"
    test.mkdir()
    for name in FILES:
        shutil.copyfile(tmp / PREFIX / "Save" / name, test / name)
    for name in ("Probe.csproj.in", "Linked.cs"):
        shutil.copyfile(BASE / "writer_probe" / name, test / name.removesuffix(".in"))
    stub = (BASE / "writer_probe/Probe.cs").read_text(encoding="utf-8").split("public static class Probe")[0]
    (test/"Probe.cs").write_text(stub+"class Probe { public static void Main() => Linked.Run(); }")
    subprocess.run(["dotnet", "run", "--project", "Probe.csproj"], cwd=test,
                   check=True, timeout=90, stdout=subprocess.PIPE)
    def read(folder):
        path, = (test/"StreetCrossing"/folder).glob("*.jsonl")
        return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()]
    events, signals = read("Logs"), read("Research")
    result = paired(events, signals)
    trial, = result["attempts"]
    require(trial["hazard_stop_ms"] is None and trial["research"]["eye_hits"] is None)
    require(trial["stops"] == [{"start_ms":100, "withdraw_ms":300, "stop_ms":400}])
    label = dict(runId=result["run_id"], scenarioId="linked", attempt=2, onsetMs=200, evidenceSha256="a"*64)
    annotated = paired(events, signals, [label])["attempts"][0]["hazard_stop_ms"]
    require(annotated == [200])
    return dict(source_commit=REV, origin="synthetic", unity=False, hardware=False,
                trial=trial, synthetic_annotation_ms=annotated)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        print(json.dumps(verify(Path(tmp)), indent=2))
