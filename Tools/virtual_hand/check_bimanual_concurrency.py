"""Check bimanual ownership against R19 contact, command and body observations."""
from __future__ import annotations

import argparse
import json
from pathlib import Path


CASES = {
    "LeftToRightHandover": ("Left", "Right"),
    "RightToLeftHandover": ("Right", "Left"),
    "TrackingLossRecovery": None,
    "IndependentObjects": None,
}


def normalize_order(rows, field):
    return sorted(rows, key=lambda row: row[field])


def check_handover(name, main, contacts, executor):
    issues = set()
    events = {r["event_sequence"]: r for r in contacts if r["record_kind"] == "contact_event"}
    transitions = [r for r in contacts if r["record_kind"] == "grasp_transition"]
    physical = [r for r in executor if r["event_type"] == "command" and r["accepted"]]
    owners, candidates = {}, {}
    transfers = []
    matched_transfers = set()
    for row in normalize_order(transitions, "transition_sequence"):
        obj = row["object_id"]
        kind = row["grasp_transition"]
        owner = row["owner_hand"]
        receiver = row["receiver_hand"]
        seq = row["transition_sequence"]
        before = owners.get(obj)
        trigger = events.get(row["triggering_event_sequence"])
        if kind == "GraspAcquired":
            if before is not None or owner not in {"Left", "Right"}:
                issues.add("non_unique_acquisition")
            owners[obj] = owner
        elif kind == "HandoverPending":
            if (not before or owner != before or receiver == before or not trigger or
                    (trigger["hand"], trigger["object_id"], trigger["contact_event"]) !=
                    (receiver.lower(), obj, "Down")):
                issues.add("not_a_confirmed_receiver")
            candidates[obj] = (before, receiver)
        elif kind == "HandoverCompleted":
            if (not before or candidates.pop(obj, None) != (before, owner) or before == owner or
                    not trigger or (trigger["hand"], trigger["object_id"], trigger["contact_event"]) !=
                    (before.lower(), obj, "Up")):
                issues.add("transfer_without_owner_up_and_receiver")
            command_matches = [r for r in physical if
                               (r["command_type"], r["object_id"], r["previous_owner_hand"], r["hand"],
                                r["transition_sequence"], r["command_sequence"]) ==
                               ("Transfer", obj, before, owner, seq, row["command_sequence"])]
            if len(command_matches) != 1:
                issues.add("transfer_does_not_join_one_physical_command")
            else:
                matched_transfers.add(command_matches[0]["record_sequence"])
            owners[obj] = owner
            transfers.append((obj, before, owner))
        elif kind == "HandoverAborted":
            candidates.pop(obj, None)
        elif kind in {"GraspCancelled", "GraspReleased"}:
            if before != owner or row["has_owner"]:
                issues.add("terminal_without_active_owner")
            owners.pop(obj, None)
            candidates.pop(obj, None)

    sequences = [r["transition_sequence"] for r in transitions]
    if len(sequences) != len(set(sequences)) or owners or candidates:
        issues.add("duplicate_or_unclosed_ownership")
    if matched_transfers != {r["record_sequence"] for r in physical if r["command_type"] == "Transfer"}:
        issues.add("unexpected_physical_transfer")
    if len(executor) != len({r["record_sequence"] for r in executor}):
        issues.add("duplicate_executor_record")

    expected = CASES[name]
    if expected and [(old, new) for _, old, new in transfers] != [expected]:
        issues.add("handover_direction_or_count")
    if expected and len(transfers) == 1:
        obj, old, new = transfers[0]
        active_owners = {r["owner_hand"] for r in main if r["constraint_active"] and r["object_id"] == obj}
        if active_owners != {old, new}:
            issues.add("missing_physical_owner_observation")

    if name == "LeftToRightHandover":
        failed = [r for r in main if r["phase"] == "receiver_failure_single_tip" and r["constraint_active"]]
        if not failed or any(r["owner_hand"] != "Left" for r in failed):
            issues.add("incomplete_receiver_took_ownership")
    elif name == "TrackingLossRecovery":
        loss = [r for r in transitions if r["phase"] == "tracking_loss"]
        cancels = [r for r in physical if r["terminal"] == "Cancelled"]
        attaches = normalize_order([r for r in physical if r["command_type"] == "Attach"], "record_sequence")
        if (len(loss) != 1 or loss[0]["grasp_transition"] != "GraspCancelled" or
                not any(r["transition_sequence"] == loss[0]["transition_sequence"] and
                        r["object_id"] == loss[0]["object_id"] for r in cancels) or
                len(attaches) != 2 or attaches[1]["source_epoch"] <= attaches[0]["source_epoch"] or
                any(r["constraint_active"] for r in main if r["phase"] == "tracking_loss") or transfers):
            issues.add("loss_or_recovery_authority_mismatch")
    elif name == "IndependentObjects":
        by_step = {}
        for row in main:
            if row["constraint_active"]:
                key = row["fixed_step_index"], row["object_id"]
                if key in by_step and by_step[key] != row["owner_hand"]:
                    issues.add("multiple_physical_owners")
                by_step[key] = row["owner_hand"]
        hands_by_step = {}
        for (step, _), hand in by_step.items():
            hands_by_step.setdefault(step, set()).add(hand)
        if not any(hands == {"Left", "Right"} for hands in hands_by_step.values()) or transfers:
            issues.add("independent_object_coverage")

    return {"issues": sorted(issues), "transfers": transfers}


def read_case(directory, name):
    return tuple([json.loads(line) for line in (directory / f"{name}{suffix}.ndjson")
                  .read_text(encoding="utf-8-sig").splitlines() if line.strip()]
                 for suffix in ("", ".contacts", ".executor"))


def audit(directory):
    results = {}
    for name in CASES:
        streams = read_case(directory, name)
        result = check_handover(name, *streams)
        result["reverse_input_equal"] = result == check_handover(name, *(rows[::-1] for rows in streams))
        results[name] = result
    return {"schema": "neuralife.codex-h11-001/1", "scope": "SOFTWARE_REPLAY",
            "passed": all(not r["issues"] and r["reverse_input_equal"] for r in results.values()),
            "scenarios": results}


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
