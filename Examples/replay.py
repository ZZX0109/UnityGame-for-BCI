"""Python 3.9+. File-only client for a single Unity-issued session."""
import argparse
import json
import os
from pathlib import Path
import time

SCHEMA = "neuralife/1"


def receive(file, end):
    while not file.is_file():
        if time.monotonic() > end:
            raise TimeoutError(file.name)
        time.sleep(0.025)
    return json.loads(file.read_text(encoding="utf-8-sig"))


def replay(folder, csv, timeout=35):
    folder = Path(folder).resolve()
    if str(folder).startswith(("\\\\", "//")):
        raise ValueError("Local folders only")
    end = time.monotonic() + timeout
    ticket = receive(folder / "ready.json", end)
    header = ticket["header"]
    if header["schemaVersion"] != SCHEMA or header["sessionId"] != folder.name:
        raise ValueError("Invalid ticket")
    if not any(d["device"] == "virtualHand" and "replay" in d["operations"]
               and d["hardwareWrite"] is False for d in ticket["capabilities"]):
        raise ValueError("Unsupported host")
    if len(csv.encode()) > 128000:
        raise ValueError("Recording too large")
    request = folder / "request.json"
    if (folder / "response.json").exists() or request.exists():
        raise FileExistsError("Ticket already used")
    # Keep the exclusive claim for the entire one-shot exchange.
    with (folder / "client.lock").open("x", encoding="utf8"):
        pass
    temp = folder / "request.tmp"
    with temp.open("x", encoding="utf8") as stream:
        json.dump({"header": header, "csv": csv}, stream, ensure_ascii=False, allow_nan=False)
    os.replace(temp, request)
    result = receive(folder / "response.json", end)
    if result["schemaVersion"] != SCHEMA or result["error"]:
        raise ValueError(result["error"] or "Unexpected schema")
    events = result["events"]
    if not events or events[-1]["command"] != "STOP" or result["state"]["running"]:
        raise ValueError("Session did not stop")
    if len(events) != len(result["simulatedClosed"]) or any(
        e["sessionId"] != header["sessionId"] or e["seq"] != i or
        e["source"] != "history" or e["mode"] != "replay" for i, e in enumerate(events)
    ):
        raise ValueError("Incorrect sequence or provenance")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, help="Copy folder from the Unity Local Replay scene")
    parser.add_argument("--csv", type=Path, default=Path(__file__).with_name("intent.csv"))
    parser.add_argument("--timeout", type=float, default=35)
    args = parser.parse_args()
    print(json.dumps(replay(args.folder, args.csv.read_text(encoding="utf-8-sig"), args.timeout),
                     ensure_ascii=False, indent=2))
