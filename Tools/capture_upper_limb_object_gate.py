#!/usr/bin/env python3
"""Capture the authoritative FreeHandSandbox dependency gate as JSON evidence."""

from __future__ import annotations

import argparse
import hashlib
import json
import re
from datetime import datetime, timezone
from pathlib import Path


META_RE = re.compile(r"<!-- BLACKBOARD_META (.*?) -->", re.DOTALL)
TASK_RE = re.compile(r"<!-- TASK (.*?) -->", re.DOTALL)


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def capture(board_path: Path, spec_path: Path) -> dict:
    board_bytes = board_path.read_bytes()
    board = board_bytes.decode("utf-8")
    meta_match = META_RE.search(board)
    if not meta_match:
        raise ValueError("blackboard has no BLACKBOARD_META marker")
    meta = json.loads(meta_match.group(1))
    tasks = {item["id"]: item for item in
             (json.loads(match.group(1)) for match in TASK_RE.finditer(board))}
    spec_bytes = spec_path.read_bytes()
    spec = json.loads(spec_bytes.decode("utf-8"))
    task = tasks.get(spec["id"])
    if not task:
        raise ValueError(f"task {spec['id']} is not registered on the supplied blackboard")

    dependencies = []
    for raw in spec.get("dependencies", []):
        dependency_id = raw.split()[0]
        if dependency_id == "H08/H09/H10/H11":
            dependencies.append({
                "id": raw,
                "kind": "aggregate_same_sha_evidence_gate",
                "state": "NOT_VERIFIED",
                "satisfied": False,
            })
        elif dependency_id in tasks:
            registered = tasks[dependency_id]
            state = registered["state"]
            dependencies.append({
                "id": dependency_id,
                "required": raw,
                "state": state,
                "taskVersion": registered.get("version"),
                "specVersion": registered.get("spec_version"),
                "satisfied": state == "ACCEPTED",
            })
        else:
            dependencies.append({
                "id": dependency_id,
                "required": raw,
                "state": "NOT_REGISTERED",
                "satisfied": False,
            })

    blocked = [item for item in dependencies if not item["satisfied"]]
    return {
        "schemaVersion": "neuralife.upper-limb-object-gate/1.0.0",
        "capturedAtUtc": datetime.now(timezone.utc).isoformat(),
        "result": "BLOCKED" if task["state"] == "BLOCKED" or blocked else "READY",
        "authority": {
            "blackboardPath": str(board_path.resolve()),
            "blackboardVersion": meta["version"],
            "blackboardSha256": sha256(board_bytes),
            "taskId": task["id"],
            "taskState": task["state"],
            "taskVersion": task["version"],
            "specPath": str(spec_path.resolve()),
            "specVersion": spec["spec_version"],
            "specSha256": sha256(spec_bytes),
        },
        "dependencies": dependencies,
        "unmetDependencyIds": [item["id"] for item in blocked],
        "upperLimbFallback": {
            "available": [
                "bilateral software-simulated distinct-target reach",
                "read-only adapter for an existing PhysicalGraspExecutor binding",
            ],
            "notClaimed": [
                "physical object pickup or transport",
                "left/right physical handover",
                "one-hand object fixation with other-hand manipulation",
            ],
            "reason": "The shared FreeHandSandbox gate and its exact dependency set are not accepted on one SHA.",
        },
        "reproduce": [
            "Run blackboardctl.py status under the stated blackboard root.",
            "Run this script with --blackboard pointing to blackboard.md and --spec pointing to the immutable FreeHandSandbox task spec.",
            "Compare every dependency state with ACCEPTED and verify the one-SHA H08/H09/H10/H11 gate before enabling object tasks.",
        ],
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--blackboard", type=Path, required=True)
    parser.add_argument("--spec", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--require-ready", action="store_true",
                        help="return 2 when the authoritative gate remains blocked")
    args = parser.parse_args()
    evidence = capture(args.blackboard, args.spec)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8", newline="\n") as output:
        output.write(json.dumps(evidence, ensure_ascii=False, indent=2) + "\n")
    print(json.dumps({
        "result": evidence["result"],
        "blackboardVersion": evidence["authority"]["blackboardVersion"],
        "unmetDependencyCount": len(evidence["unmetDependencyIds"]),
        "output": str(args.output.resolve()),
    }, ensure_ascii=False))
    return 2 if args.require_ready and evidence["result"] != "READY" else 0


if __name__ == "__main__":
    raise SystemExit(main())
