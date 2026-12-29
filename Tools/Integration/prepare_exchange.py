"""Recreate the local 406/407 regression inputs from the archived synthetic run.

python Tools/Integration/prepare_exchange.py <repeat12/pinch> <empty-output>
Set NEURALIFE_EXCHANGE_REPLAY to the new folder. Run the individual Explicit
methods of ExchangeReplayChecks. The 406 clip ends at the original failure
and cannot establish the later handover. Run the ordinary transfer tests too.
"""
import argparse
import hashlib
import json
from pathlib import Path

FIXTURES = {
    "exchange-406-Left": (539, "7e5521c14f794f0273c45db9d4db11c6373e531738523498f6598a423ef862c6"),
    "exchange-407-Right": (1724, "7c9836518564d3a792d5ce979243f23690f84040d0913f8c855fcc19c681006b"),
}


def extract(path, session):
    count, expected = FIXTURES[session]
    commands = []
    with path.open("rb") as rows:
        for row in rows:
            if b'"kind":"input"' not in row:
                continue
            frame = json.loads(row)
            if not (frame.get("source") == "SyntheticDesktop" and
                    frame.get("session") == session and frame.get("schema") == "hoi/2" and
                    frame.get("step") == 56 + len(commands) and
                    frame.get("targets") == [404, 405, 406, 407] and
                    frame.get("rightSource") == "MANUAL" and
                    frame.get("left") is True and frame.get("right") is True and
                    abs(frame["dt"] - .02) < 1e-7):
                raise ValueError(f"{session}: only the archived synthetic commands are supported")
            commands.append(row)
    data = b"".join(commands)
    if len(commands) != count or hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"{session}: missing or changed synthetic commands")
    return data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pinch", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    inputs = {s: extract(args.pinch / s / "events.ndjson", s) for s in FIXTURES}
    args.output.mkdir(parents=True, exist_ok=False)
    for name, data in inputs.items():
        with (args.output / (name + ".ndjson")).open("xb") as out:
            out.write(data)
        print(name, *FIXTURES[name])


if __name__ == "__main__":
    main()
