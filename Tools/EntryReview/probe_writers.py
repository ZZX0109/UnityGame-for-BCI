"""Run the pinned C# log writers on synthetic inputs with temporary .NET 8 storage stubs."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from street import street
from entry import require

REV = "5d2b2351070974c0c87d73927c36bc864b46ad8e"
FILES = {
    "StreetEventLog.cs": "fd01cfdc4e1245a000a5aad5e9a9e252e5d86dae5a206ef50f72e04897ee60a5",
    "StreetResearchLog.cs": "d1e31e5a104cce0493f00fbc66d08639ecb7bbc2825525523053b5ee9c267364",
}
BASE = Path(__file__).resolve().parent


def verify(directory):
    for name, pin in FILES.items():
        raw = subprocess.check_output(
            ["git", "show", f"{REV}:Assets/StreetCrossing/Scripts/Save/{name}"], cwd=BASE)
        require(hashlib.sha256(raw).hexdigest() == pin, f"Unexpected writer {name}")
        (directory / name).write_bytes(raw)
    for name in ("Probe.cs", "Probe.csproj.in"):
        shutil.copyfile(BASE / "writer_probe" / name, directory / name.removesuffix(".in"))
    subprocess.run(["dotnet", "run", "--project", "Probe.csproj"], cwd=directory,
                   check=True, timeout=90, stdout=subprocess.PIPE)
    rows = {}
    for path in (directory / "StreetCrossing").glob("*/*.jsonl"):
        data = [json.loads(line) for line in path.read_text(encoding="utf-8-sig").splitlines()]
        key = (path.parent.name, data[0]["scenarioId"])
        require(key not in rows)
        rows[key] = data
    require(len(rows) == 3)
    events = rows["Logs", "fixture"]
    camera = rows["Research", "fixture"]
    tracker = rows["Research", "tracker-fixture"]
    require(events[0]["sessionId"] != camera[0]["sessionId"])
    event_report = street(events)
    attempt = event_report["attempts"][0]
    require(attempt["seed"] == 42 and attempt["hazard_stop_ms"] is None)
    require(event_report["counters"] == {"NearMiss": 1, "CrossingEnd": 1})
    head = street(camera)
    require(head["counters"] == {"eye_absent": 1, "camera-orientation_measured": 1, "bci_absent": 1})
    require(head["attempts"][0]["eye_samples"] == 0)
    require(head["attempts"][0]["gaze_absent_ms"] == [[0, None]])
    eye = street(tracker)
    require(eye["counters"] == {"eye_metadata": 1, "eye_samples": 1})
    require(eye["attempts"][0]["eye_hits"] is None)
    return dict(source_commit=REV, origin="synthetic", unity=False, hardware=False,
                distinct_sessions=True, events=event_report, no_device=head, simulated_tracker=eye)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        print(json.dumps(verify(Path(tmp)), indent=2))
