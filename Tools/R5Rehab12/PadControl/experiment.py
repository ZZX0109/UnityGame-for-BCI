"""Frozen paired protocol. No model fitting or policy selection on the held-out objects."""

import argparse
import csv
import hashlib
import importlib.metadata
import json
from pathlib import Path

import pybullet as p

from archive import ARCHIVE, replay
from control import Feedback
from scene import base, trial

DEV = range(128)
TEST = range(10000, 10128)
PRIMARY = ("normal", "reduced")
CONTROLS = ("slick", "no_thumb", "blind_thumb", "cut_thumb", "blind_support")
ARMS = ("original", "high_open", "landing", "fixed", "high", "adaptive")


def plan():
    for seed in DEV:
        for mode in base.GRASPS:
            for condition in PRIMARY:
                yield "development", seed, mode, condition, "adaptive"
    for seed in TEST:
        for mode in base.GRASPS:
            for condition in PRIMARY:
                for policy in ARMS:
                    yield "held_out", seed, mode, condition, policy
            for condition in CONTROLS:
                yield "control", seed, mode, condition, "adaptive"


def protocol():
    files = [Path(__file__).with_name(s + ".py") for s in ("scene", "control", "experiment")]
    files += [Path(base.__file__), ARCHIVE]
    return {
        "pybullet": importlib.metadata.version("pybullet"),
        "api": p.getAPIVersion(),
        "development": [DEV.start, DEV.stop - 1],
        "held_out": [TEST.start, TEST.stop - 1],
        "primary": PRIMARY,
        "arms": ARMS,
        "controls": CONTROLS,
        "attempts": sum(1 for _ in plan()),
        "archive": 1920,
        "sources": {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in files},
    }


def run_one(split, seed, mode, condition, arm, trace=None):
    control = None if arm in ("original", "high_open") else Feedback(arm)
    row = trial(seed, mode, condition, control, trace, 9.6 if arm == "high_open" else 4.8)
    stop = control.stop if control else ""
    passed = row["outcome"] == "placed" and not stop
    return dict(
        split=split,
        arm=arm,
        **row,
        accepted=int(passed),
        stop=stop,
        stop_tick=control.stop_tick if control else -1,
        touchdown=control.touchdown if control else -1,
        release_tick=control.release if control else 218,
        prior_support=control.support_at_release if control else -1,
        boosts=control.raised if control else 0,
    )


def execute(folder, reuse_archive):
    folder.mkdir(exist_ok=True, parents=True)
    spec = protocol()
    frozen = json.dumps(spec, sort_keys=True, indent=2) + "\n"
    (folder / "protocol.json").write_text(frozen)
    if not reuse_archive:
        replay(folder)
    if not (folder / "archive.csv").exists():
        raise ValueError("Missing prior replay")
    with (folder / "trials.csv").open("w", newline="") as f:
        writer = None
        for i, item in enumerate(plan(), 1):
            row = run_one(*item)
            if writer is None:
                writer = csv.DictWriter(f, list(row), lineterminator="\n")
                writer.writeheader()
            writer.writerow(row)
            if i % 192 == 0:
                print("Computed", i, "of", spec["attempts"], flush=True)
                f.flush()
    if protocol() != spec:
        raise RuntimeError("Protocol changed during the experiment")
    print("Completed", i, "paired protocol rows")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    parser.add_argument(
        "--reuse-archive", action="store_true", help="Use a prior archive.csv produced by archive.py"
    )
    args = parser.parse_args()
    p.connect(p.DIRECT)
    try:
        execute(args.out, args.reuse_archive)
    finally:
        p.disconnect()
