"""Offline consistency checks for the shipped files and saved receipts, not a Unity run."""
from pathlib import Path
import hashlib
import json
import math
import tarfile

root = Path(__file__).resolve().parents[1]
proof = root / "Evidence"


def lines(name):
    return (proof / name).read_text(encoding="utf-8-sig").splitlines()


def digest(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def check(ok, what):
    if not ok:
        raise ValueError(what)


sha, name = lines("release.sha256")[0].split()
package = root / "Package"
check(name == "Dist/com.neuralife.sdk-1.0.0.tgz" and digest(root / name) == sha, "archive digest")
sources = {"package/" + p.relative_to(package).as_posix(): p for p in package.rglob("*")
           if p.is_file() and p.name != "LocalReplay.meta"}
with tarfile.open(root / name, "r:gz") as tar:
    check(sorted(tar.getnames()) == sorted(sources), "package member list")
    for part in tar:
        check(part.isfile() and tar.extractfile(part).read() == sources[part.name].read_bytes(), part.name)
print("PASS tarball matches source and tested SHA-256", sha)
base = json.loads("\n".join(lines("baseline.json")))
heads = {ref: value for value, ref in map(str.split, lines("remote.txt"))}
check(len(heads) == len(base["trees"]) == 7 and all(
    heads["refs/heads/" + item["branch"]] == item["sha"] for item in base["trees"]), "baseline heads")
csv = root / "Examples/intent.csv"
check(digest(csv) == base["fixtureSha256"] == digest(package / "Samples~/LocalReplay/intent.txt"), "fixture")
check(base["legacyDuplicate"] == ["PRED,STOP,False"] * 5, "duplicate baseline")
print("PASS seven recorded branch heads and identical replay input")
host = lines("hosts.txt")
check([line.split()[:2] for line in host] ==
      [["PASS", x] for x in ["GLOVE", "GAZE", "EEG", "GRASP", "FEEDBACK"]], "host adapters")
check(lines("release-install.txt")[1:] == [
    "com.neuralife.sdk@1.0.0", "LocalTarball", "sample=Local Replay",
    "dependencies=com.unity.modules.imgui"], "Unity install")
checks = lines("dotnet.txt")
check(len(set(checks)) == len(checks) == 26 and all(row.startswith("PASS ") for row in checks)
      and "PASS R2_atomic_rejection" in checks, ".NET checks")
check(lines("examples-run.txt") == checks + [
    "PASS simulation_and_glove_json_examples",
    "PASS decoded_feedback_binding_and_reconnect"], "examples and host binding")
client = lines("client.txt")
check(client[-1] == "OK" and len([s for s in client if s.endswith(" ... ok")]) == 7, "Python tests")
check(lines("release-scene.txt") == checks + [
    "PASS imported_scene_in_play_mode events=5 terminal=STOP",
    "PASS Python_to_Unity events=5 state=stopped"], "Play Mode checks")
print("PASS saved host compile, installation and matching 26 protocol checks plus 2 Play Mode checks")
reply = json.loads("\n".join(lines("release-python.json")))
check(reply["schemaVersion"] == "neuralife/1" and not reply["error"], "response")
events = reply["events"]
states = reply["simulatedClosed"]
check(len(events) == 5 and states == [False, True, True, False, None], "state transitions")
check(len({e["sessionId"] for e in events}) == 1 and events[0]["sessionId"], "session")
rows = []
last_time = 0
for i, (e, closed) in enumerate(zip(events, states)):
    check(e["seq"] == e["rawSeq"] == i and e["rawTime"] == 100 * i and e["rawUnit"] == "ms", "raw sequence")
    check(e["source"] == "history" and e["mode"] == "replay" and e["nature"] == "estimated"
          and e["hand"] == "right" and e["clockId"] == "monotonic-" + e["sessionId"]
          and e["trialId"] == "python-demo" and e["validity"] == "valid" and not e["error"], "provenance")
    check(e["receivedTime"] >= last_time and 0 <= e["receivedTime"] - e["sampleTime"] <= .25
          and math.isclose(e["sampleTime"], events[0]["sampleTime"] + i / 10, abs_tol=1e-8), "timestamps")
    last_time = e["receivedTime"]
    rows.append(f"{e['profile']},{e['command']},{bool(closed)}")
check(rows == base["legacyValid"], "old/new R2 results")
end = reply["state"]
check(not end["running"] and end["phase"] == "stopped" and end["observations"] == []
      and all(end.get(k) is None for k in ("intent", "simulatedClosed", "sessionId", "trialId", "clockId")), "reset")
print("PASS recorded Python round trip, 5/5 R2 states equivalent, stopped and cleared")
