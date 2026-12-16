"""Pair original, label-free predictions with Unity commands and measured normalized channels."""
import argparse
from bisect import bisect_right
from ctypes import c_float
from itertools import groupby
import json
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import replay_audit as audit
import uhd_commands as commands
import uhd_score as score


def measure(poses, digit):
    other = [i for i in range(20) if i//4 != digit or i%4 == 3]
    active = [digit*4+i for i in range(3)]
    audit.check(poses and all(len(p["applied20"]) == 20 and
                             all(type(v) in (float, int) and 0 <= v <= 1 for v in p["applied20"])
                             for p in poses), "Invalid extension observations")
    drift = max(abs(p["applied20"][i]-.5) for p in poses for i in other)
    delta = min(.5-poses[-1]["applied20"][i] for i in active)
    audit.check(drift <= .02 and delta >= .48, "Unexpected motion outside selected digit or weak extension")
    return dict(max_inactive_deviation=drift, minimum_final_extension=delta, steps=len(poses))


def verify_steps(records, session, wire):
    """Require one routed observation on every physics step, including gaps and pauses."""
    # Unity stores float32 settings. EegHandPlayback rounds the interval only
    # for the playback clock. The simulation clock advances even while paused.
    dt = c_float(session["fixedDeltaTime"]).value
    speed = c_float(session["speed"]).value
    audit.check(math.isfinite(dt) and round(dt, 9) > 0 and .5 <= speed <= 2,
                "Invalid Unity clock settings")
    stride = round(dt, 9)*speed
    starts = [p["time_s"] for p in wire]
    ends = [round(p["time_s"] + p["duration_s"], 9) for p in wire]
    frames = {p["seq"]: [] for p in wire if p["seq"] % 3 == 2}
    counts = [0]*(len(wire)+1)
    previous = None
    step = ticks = paused = 0
    for step, (logged, batch) in enumerate(groupby(records, key=lambda x: x["step"]), 1):
        rows = list(batch)
        obs = rows[-1]
        where = f"physics step {step}"
        audit.check(type(logged) is int and logged == step, f"{where}: missing or reordered step")
        audit.check(type(obs["paused"]) is bool, f"{where}: invalid pause flag")
        if step == 1:
            origin = obs["fixed_s"]
        elif not obs["paused"]:
            ticks += 1
        paused += obs["paused"]
        position = obs["playback_s"]
        audit.check(abs(obs["fixed_s"]-origin-(step-1)*dt) <= 1e-6 and
                    abs(position-ticks*stride) <= 1e-8 and 0 <= position < ends[-1],
                    f"{where}: invalid fixed or playback clock")
        # Resolve the active half-open command directly from the verified
        # schedule. A NO_DATA event must never displace a commanded pose.
        seq = bisect_right(starts, position)
        if seq and position >= ends[seq-1]:
            seq = 0
        kinds = ["sample"] if seq == previous else ["submit", "applied"]
        audit.check([r["kind"] for r in rows] == kinds and obs["routed"] is True and
                    all(type(r["seq"]) is int and r["seq"] == seq and r["targetAccepted"] is True
                        and r["paused"] is obs["paused"] and r["fixed_s"] == obs["fixed_s"]
                        and r["playback_s"] == position for r in rows),
                    f"{where}: expected {kinds} for seq {seq}")
        counts[seq] += 1
        previous = seq
        if seq in frames:
            frames[seq].append(obs)
    # The finishing FixedUpdate releases control before ObserveHand runs.
    audit.check(min(counts[1:]) > 0 and (ticks+1)*stride >= ends[-1]-1e-9,
                "Incomplete phase or truncated tail of last command")
    return frames, dict(physics_steps=step, paused_steps=paused, no_data_steps=counts[0],
                        command_steps=sum(counts[1:]), fixedDeltaTime=dt)


def run_checks(folder, prediction, inventory, wire, run):
    session = json.loads((folder/"session.json").read_bytes())
    audit.check(session["source"] == "EEG_DIGIT_COMMAND" and session["subject"] == "S2"
                and session["run"] == f"R{run:02}", "Wrong recording")
    summary, report = audit.audit(prediction, folder, inventory)
    audit.check(summary["complete"] and summary["settled"] == 75 and not summary["held_or_bound"],
                "Incomplete or constrained replay")
    raw = [json.loads(line) for line in prediction.read_bytes().splitlines()]
    audit.check(wire == raw, "Commands differ from original predicted class")
    with (folder/"control_trace.jsonl").open(encoding="utf8") as f:
        frames, coverage = verify_steps(map(json.loads, f), session, wire)
    summary.update(coverage)
    trials = []
    for seq, poses in frames.items():
        command = wire[seq-1]
        digit = command["values"].index(0.)
        audit.check(digit == report[seq-1]["predicted_digit"], "Changed predicted digit")
        trials.append(dict(trial_id=command["trial_id"], predicted=score.FINGERS[digit],
                           settled_fixed_s=report[seq-1]["settled_fixed_s"], **measure(poses, digit)))
    return dict(replay=summary, trials=trials)


def evaluate(root, split):
    src = root/"UHD"/split
    out = root/("Unity-"+split)
    runs = score.RUNS[split]
    rows, sha = score.read_rows(src/"predictions.jsonl", runs, True)
    inv, wire = commands.build(rows, runs)
    inventory = src/"playback/inventory.json"
    audit.check(json.loads(inventory.read_bytes()) == dict(inv, prediction_sha256=sha),
                "Changed classifier output or source inventory")
    checks = {}
    for run in runs:
        name = f"R{run:02}"
        checks[name] = run_checks(out/("LeeUHD-"+name), src/("playback/predictions/"+name+".jsonl"),
                                  inventory, wire[run], run)
    trials = [t for v in checks.values() for t in v["trials"]]
    result = dict(runs=checks, n=len(trials),
                  digit_counts={d: sum(t["predicted"] == d for t in trials) for d in score.FINGERS},
                  max_inactive_deviation=max(t["max_inactive_deviation"] for t in trials),
                  minimum_final_extension=min(t["minimum_final_extension"] for t in trials),
                  interpretation="Normalized Unity control channels, not physical joint angles. "
                                 "Non-target flexion and all five spread/opposition channels are "
                                 "measured against neutral 0.5 at every physics step during each "
                                 "one-second extension on the playback clock.")
    (out/"isolation.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf8")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--split", choices=("pilot", "development", "test"), required=True)
    args = parser.parse_args()
    summary = evaluate(args.root, args.split)
    print(summary["digit_counts"], summary["max_inactive_deviation"], summary["minimum_final_extension"])
