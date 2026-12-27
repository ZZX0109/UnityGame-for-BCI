"""Read-only archive audit. No synthesized missing rigid-body or user-intent fields."""

import gzip, sys, json, hashlib
from collections import Counter, defaultdict
from trial import ROOT, dump
from pathlib import Path


def adl(path):
    owners = {}
    duplicate = 0
    stale = 0
    lost = {}
    recover = []
    steps = 0
    grips = Counter()
    slip = []
    pen = []
    counts = Counter()
    done = False
    dt = None
    with gzip.open(path) as f:
        for raw in f:
            if not any(
                a in raw
                for a in (
                    b'"kind":"task"',
                    b'"kind":"skin"',
                    b'"RecordKind":"grasp_transition"',
                    b'"kind":"input"',
                )
            ):
                continue
            r = json.loads(raw)
            k = r.get("kind", r.get("RecordKind"))
            if k == "input":
                dt = r["dt"]
            elif k == "task":
                task = r["task"]
                steps += 1
                done |= bool(
                    r["poured"]
                    or r["slices"] > 0
                    or r["inserted"]
                    or r["delivered"]
                    or r["unlockedAndLifted"]
                )
            elif k == "grasp_transition":
                t = r["GraspTransition"]
                obj = r["ObjectId"]
                h = r["Hand"]
                grips[t] += 1
                if t == "GraspAcquired":
                    duplicate += int(obj in owners)
                    owners[obj] = h
                if t == "GraspReleased":
                    stale += int(owners.pop(obj, None) != h)
            elif k == "skin":
                key = (r["hand"], r["id"], r["digit"])
                if r["valid"]:
                    if key in lost:
                        recover.append(r["step"] - lost.pop(key))
                    pen.append(max(0, -r["gap"]))
                    if r["held"] and r["velocityValid"]:
                        slip.append(r["slipM"])
                else:
                    lost.setdefault(key, r["step"])
    if not steps:
        return dict(
            task=None, session=path.parent.name, steps=0, reason="no task events"
        )
    return dict(
        task=task,
        session=path.parent.name,
        steps=steps,
        achieved=done,
        transitions=dict(grips),
        duplicate=duplicate,
        unmatched_release=stale,
        unintended_release=None,
        palm_slip_mm=None,
        max_held_skin_slip_mm=max(slip) * 1000 if slip else None,
        peak_skin_overlap_mm=max(pen) * 1000 if pen else None,
        skin_recovery_ms=max(recover) * dt * 1000 if recover and dt else None,
    )


def exchange(path):
    rows = [json.loads(line) for line in path.open()]
    obs = defaultdict(set)
    lost = None
    rec = []
    owners = []
    matched = []
    for r in rows:
        key = (r["fixed_step_index"], r["object_id"])
        if r["has_owner"]:
            obs[key].add(r["owner_hand"])
            if not owners or owners[-1] != r["owner_hand"]:
                owners.append(r["owner_hand"])
        if r["expectation_applicable"]:
            matched.append(r["expectation_met"])
        if not r["tracking_running"] and lost is None:
            lost = r["fixed_time_s"]
        if r["tracking_running"] and lost is not None:
            rec.append((r["fixed_time_s"] - lost) * 1000)
            lost = None
    return dict(
        task=path.stem,
        frames=len(rows),
        owners=owners,
        matched=sum(matched),
        checks=len(matched),
        terminal_overlap=rows[-1]["goal_overlap"],
        palm_slip_mm=max(r["slip_m"] for r in rows) * 1000,
        duplicate=sum(len(s) > 1 for s in obs.values()),
        unintended_release=None,
        penetration_mm=None,
        recovery_ms=max(rec) if rec else None,
    )


def inspect():
    root = ROOT / "evidence"
    file = ROOT / "Assets/VirtualHand/Experiments/PhysicalGrasp/BilateralTaskSuite.cs"
    names = ["PourMilk", "CutPotato", "UnscrewLid", "CapPen", "CarryTray"]
    if not all(n + " = " + str(i) in file.read_text() for i, n in enumerate(names)):
        raise ValueError("task mapping")
    output = []
    for n in names:
        sessions = sorted(
            (root / "HOI").glob(
                ("pour-*" if n == "PourMilk" else "input-" + n + "-*")
                + "/events.ndjson.gz"
            )
        )
        for path in sessions:
            q = adl(path)
            if q["task"] not in (None, n):
                raise ValueError("mix")
            output.append(q)
    return dict(
        ids=names,
        adl=output,
        exchange=[
            exchange(f) for f in sorted((root / "R19/traces").glob("*Handover.ndjson"))
        ],
    )


if __name__ == "__main__":
    dump(sys.argv[1], inspect())
