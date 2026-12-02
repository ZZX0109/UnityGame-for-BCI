"""Audit R19 contact authority and physical bindings from the three trace streams."""
from __future__ import annotations

import argparse
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path


TERMINAL_BY_TRANSITION = {"GraspReleased": "Released", "GraspCancelled": "Cancelled"}


def read_trace(path):
    data = path.read_bytes()
    rows = [json.loads(line) for line in data.decode("utf-8-sig").splitlines() if line.strip()]
    return rows, sha256(data).hexdigest()


def identity(row, *, mapped=False):
    if mapped:
        return (row["object_id"], row["owner_hand"], row["transition_sequence"],
                row["command_sequence"], row["mapper_observation_epoch"],
                row["mapper_observation_revision"], row["preview_command"])
    return (row["object_id"], row["hand"], row["transition_sequence"],
            row["command_sequence"], row["source_epoch"], row["source_revision"], row["command_type"])


def check_episode(main, contacts, executor):
    issues = set()
    mapped = {}
    for row in contacts:
        if row["record_kind"] != "grasp_transition" or not row["mapper_accepted"]:
            continue
        key = identity(row, mapped=True)
        if key in mapped or not row["has_mapper_observation"]:
            issues.add("invalid_or_duplicate_mapping")
        mapped[key] = row["grasp_transition"]

    matched = set()
    live = {}
    terminals = Counter()
    counts = Counter()
    sequence, epoch = 0, -1
    for row in executor:
        obj, hand, _, _, current_epoch, _, command = key = identity(row)
        next_sequence = row["record_sequence"]
        reset = next_sequence == 1 and not live and current_epoch > epoch
        if next_sequence != sequence + 1 and not reset:
            issues.add("executor_order_or_gap")
        sequence, epoch = next_sequence, current_epoch

        event = row["event_type"]
        terminal = row["terminal"]
        if event == "physics_step":
            if live.get(obj) != hand:
                issues.add("physics_without_live_binding")
            continue
        if not row["accepted"]:
            continue
        if event != "command":
            # A physical drop may close a live constraint independently of an input command.
            if terminal != "Dropped" or live.get(obj) != hand:
                issues.add("unexpected_executor_terminal")
            else:
                del live[obj]
                terminals[terminal] += 1
            continue

        transition = mapped.get(key)
        if transition is None or key in matched:
            issues.add("unmatched_or_duplicate_executor_command")
        matched.add(key)
        counts[command] += 1
        if command == "Attach":
            if obj in live or hand not in {"Left", "Right"} or transition != "GraspAcquired":
                issues.add("attach_without_unique_owner")
            live[obj] = hand
        elif command == "Transfer":
            previous = row["previous_owner_hand"]
            if live.get(obj) != previous or hand == previous or transition != "HandoverCompleted":
                issues.add("transfer_without_owner_change")
            live[obj] = hand
        elif command == "Release":
            if live.get(obj) != hand:
                issues.add("terminal_without_binding")
            if TERMINAL_BY_TRANSITION.get(transition) != terminal:
                issues.add("terminal_reason_mismatch")
            live.pop(obj, None)
            terminals[terminal] += 1
        elif command != "Update" or live.get(obj) != hand or transition != "GraspMaintained":
            issues.add("unexpected_or_unauthorized_update")

    if set(mapped) != matched:
        issues.add("missing_three_stream_command_join")
    if live or counts["Attach"] != sum(terminals.values()):
        issues.add("unclosed_binding_episode")

    commands_in_trace = {key[:4] for key in matched}
    active_samples = [(row["object_id"], row["owner_hand"], row["transition_sequence"], row["command_sequence"])
                      for row in main if row["constraint_active"]]
    if any(key not in commands_in_trace for key in active_samples):
        issues.add("unmatched_active_body_sample")
    if not main or any(row["source_type"] != "REPLAY" or row["physics_source"] != "UNITY_SIMULATION"
                       for row in main):
        issues.add("invalid_simulation_provenance")
    if any(row["expectation_applicable"] and not row["expectation_met"] for row in main):
        issues.add("failed_scene_expectation")
    return {"issues": sorted(issues), "commands": dict(counts), "terminals": dict(terminals),
            "active_body_samples": len(active_samples), "matched_commands": len(matched)}


def inspect_mass_profiles(contacts, executor):
    """Record the authored acquire boundary separately from command/terminal closure."""
    profiles = {}
    accepted = {identity(row) for row in executor if row["event_type"] == "command" and row["accepted"]}
    for tag, label in (("low", "low_mass_low_friction"), ("high", "high_mass_high_friction")):
        opening = [row for row in contacts if row["phase"].startswith(tag + "_")
                   and row["grasp_transition"] == "GraspAcquired" and row["mapper_accepted"]]
        closing = [row for row in contacts if row["phase"] == tag + "_profile_release"
                   and row["grasp_transition"] in TERMINAL_BY_TRANSITION and row["mapper_accepted"]]
        profiles[tag] = {
            "attach_phase": opening[0]["phase"] if len(opening) == 1 else None,
            "closed": len(opening) == len(closing) == 1 and
                      identity(opening[0], mapped=True) in accepted and
                      identity(closing[0], mapped=True) in accepted and
                      opening[0]["object_id"] == closing[0]["object_id"] and
                      opening[0]["mapper_observation_epoch"] == closing[0]["mapper_observation_epoch"],
        }
        profiles[tag]["acquired_before_motion"] = profiles[tag]["attach_phase"] == label + "_acquire"
    return profiles


def audit(directory):
    scenarios = {}
    for main_path in sorted(directory.glob("*.ndjson")):
        if "." in main_path.stem:
            continue
        main, main_sha = read_trace(main_path)
        contacts, c_sha = read_trace(main_path.with_suffix(".contacts.ndjson"))
        executor, e_sha = read_trace(main_path.with_suffix(".executor.ndjson"))
        result = check_episode(main, contacts, executor)
        result["sha256"] = {"main": main_sha, "contacts": c_sha, "executor": e_sha}
        if main_path.stem == "MassFrictionComparison":
            result["profiles"] = inspect_mass_profiles(contacts, executor)
            if any(not p["closed"] or not p["acquired_before_motion"] for p in result["profiles"].values()):
                result["issues"].append("mass_profile_acquisition_gate")
        scenarios[main_path.stem] = result
    return {"schema": "neuralife.codex-h09-001/1", "scope": "SOFTWARE_REPLAY",
            "passed": len(scenarios) == 12 and all(not r["issues"] for r in scenarios.values()),
            "scenarios": scenarios}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace_directory", type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    report = audit(args.trace_directory)
    args.output.write_text(json.dumps(report, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
