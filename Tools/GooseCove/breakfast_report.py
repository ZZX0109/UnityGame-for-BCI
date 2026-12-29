"""Offline breakfast/1 JSONL report. Files are read in the supplied order.

Keep input, level, layout, hand, seed, platform, build, assistance and
station authority separate. Started counts
distinct run IDs, including incomplete logs. Completion divides completed
valid runs by all valid runs. An attempted but abandoned order counts
as valid and incomplete unless interrupted or structurally invalid. A withdrawal
before attempt 1 is invalid. Counters include failed attempts and invalid runs.
Total and active milliseconds are summed only for structurally complete logs.
The reporter never supplies missing milestones or estimates hand motion.
"""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import sys


CONTEXT = ("platform", "build", "assistance", "permission", "clock")
GROUP = ("source", "level", "layout", "hand", "seed", *CONTEXT)
INTS = ("level", "hand", "seed", "seq", "ms", "activeMs", "attempt", "slot",
        "objectId", "ticket", "boxMm", "x", "y", "z")
INTERRUPTIONS = {"tracking_lost", "timeout", "dock_lost", "stale", "focus_lost", "invalid_pose",
                 "interrupted", "camera_lost"}
END = {"complete", "aborted"}
MILESTONES = ("contact", "stable", "lift", "enter", "release", "settling", "rest", "confirm")
OTHER = {"start", "pause", "resume", "hint", "cancel", "reject", "open", "slide",
         "recover", "view_reset", "touch_box", "push", "cleared"}
FAILURES = ("wrong_item", "duplicate", "blocked", "collision", "fell", "support_lost", "tracking_lost")
COUNTS = ("attempts", "confirmed", "duplicate_confirm", *FAILURES, "recover", "view_reset", "hint")


def read(lines):
    """Keep first observations, flag conflicting retransmissions and never sort by seq."""
    runs, problems = defaultdict(dict), defaultdict(set)
    for n, raw in enumerate(lines, 1):
        if not raw.strip():
            continue
        try:
            row = json.loads(raw)
        except ValueError as exc:
            raise ValueError(f"Line {n}: malformed JSON") from exc
        if not isinstance(row, dict) or not isinstance(row.get("runId"), str) or not row["runId"].strip():
            raise ValueError(f"Line {n}: no runId")
        key = row["runId"]
        if (row.get("version") != "breakfast/1" or
                any(type(row.get(k)) is not int for k in INTS) or
                row.get("source") not in ("Mouse", "Synthetic", "External") or
                not isinstance(row.get("layout"), str) or not row["layout"] or
                row["level"] not in range(6) or row["hand"] not in (0, 1) or
                row["seed"] <= 0 or not isinstance(row.get("action"), str) or
                row.get("reason") is not None and not isinstance(row["reason"], str)):
            raise ValueError(f"Line {n}: invalid breakfast/1 fields for {key}")
        # Legacy fixtures omit context. They must never merge into a known build or mode.
        for field in CONTEXT:
            if not isinstance(row.setdefault(field, ""), str):
                raise ValueError(f"Line {n}: invalid {field} for {key}")
        by_seq = runs[key]
        seq = row["seq"]
        if seq in by_seq:
            if by_seq[seq] != row:
                problems[key].add("conflicting_retransmission")
            continue
        if seq != len(by_seq) + 1:
            problems[key].add("sequence_gap_or_reversal")
        by_seq[seq] = row
    for key, by_seq in runs.items():
        yield list(by_seq.values()), problems[key]


def summarize(rows, problems):
    first, last = rows[0], rows[-1]
    settings = {k: first[k] for k in ("runId", *GROUP)}
    goal = 2 if first["level"] == 3 else 1
    if first["action"] != "start" or first["attempt"] != 0 or first["slot"] != 0:
        problems.add("missing_start")
    if last["action"] not in END:
        problems.add("missing_terminal")
    counts, invalid, attempts = Counter(), set(), []
    previous = first
    current = None
    milestones = []
    paused = False
    confirmed = set()
    for i, row in enumerate(rows):
        action, why = row["action"], row.get("reason") or ""
        if any(row[k] != v for k, v in settings.items()):
            problems.add("changed_settings")
        if ((i and action == "start") or (i < len(rows) - 1 and action in END) or
                action not in END | OTHER and action not in MILESTONES):
            problems.add("invalid_action")
        elapsed = row["ms"] - previous["ms"]
        active = row["activeMs"] - previous["activeMs"]
        if (not 0 <= row["activeMs"] <= row["ms"] or not 0 <= active <= elapsed or
                paused and active or action == "pause" and paused or action == "resume" and not paused):
            problems.add("invalid_time")
        if action in ("pause", "resume"):
            paused = action == "pause"
        if action in ("reject", "cancel", "aborted"):
            if why in INTERRUPTIONS:
                invalid.add(why)
            # recover/view_reset and aborted can repeat the last cancellation reason.
            if why in FAILURES and (action != "aborted" or previous.get("reason") != why):
                counts[why] += 1
        if action in ("hint", "recover", "view_reset"):
            counts[action] += 1
        if row["attempt"] != previous["attempt"]:
            if (row["attempt"] != previous["attempt"] + 1 or action not in ("contact", "reject") or
                    current or row["ticket"] <= previous["ticket"] or row["slot"] != len(confirmed)):
                problems.add("invalid_attempt_start")
            milestones = []
            current = {**settings, **{k: row[k] for k in ("attempt", "ticket", "slot", "objectId", "boxMm")},
                       "startMs": row["ms"], "startActiveMs": row["activeMs"],
                       "outcome": "unfinished", "reason": None, "ms": None, "activeMs": None,
                       "eventsMs": {k: None for k in MILESTONES}}
            attempts.append(current)
        if action in MILESTONES:
            if not current or any(current[k] != row[k] for k in ("ticket", "slot", "objectId")):
                problems.add("unbound_milestone")
            elif current["eventsMs"][action] is None:
                current["eventsMs"][action] = row["ms"]
                milestones.append(action)
            elif action not in ("enter", "rest"):
                problems.add("duplicate_milestone")
        if action == "confirm":
            if row["slot"] in confirmed:
                counts["duplicate_confirm"] += 1
                problems.add("duplicate_confirm")
            if (row["slot"] >= goal or row["slot"] != len(confirmed) or
                    row["objectId"] != 601 + row["slot"]):
                problems.add("invalid_slot")
            if tuple(milestones) != MILESTONES:
                problems.add("incomplete_transfer")
            confirmed.add(row["slot"])
        if current and action in ("reject", "cancel", "confirm"):
            current.update(outcome=action, reason=why or None, ms=row["ms"] - current["startMs"],
                           activeMs=row["activeMs"] - current["startActiveMs"])
            current = None
        previous = row

    counts.update(attempts=len(attempts), confirmed=len(confirmed))
    if current:
        problems.add("unfinished_attempt")
    if (last["action"] == "complete") != (len(confirmed) == goal):
        problems.add("inconsistent_result")
    if last["action"] == "aborted" and not attempts:
        invalid.add("withdrawn_before_attempt")
    valid = not problems and not invalid
    run = {**settings, "outcome": last["action"] if last["action"] in END else "unfinished",
           "reason": last.get("reason") or None, "valid": valid, "issues": sorted(problems | invalid),
           "ms": None if problems else last["ms"] - first["ms"],
           "activeMs": None if problems else last["activeMs"] - first["activeMs"],
           **{k: counts[k] for k in COUNTS}}
    return run, attempts


def report(lines):
    groups, runs, attempts = defaultdict(Counter), [], []
    for rows, issues in read(lines):
        run, details = summarize(rows, issues)
        runs.append(run)
        attempts.extend(details)
        counts = groups[tuple(run[k] for k in GROUP)]
        counts.update(started=1, valid=int(run["valid"]), invalid=int(not run["valid"]),
                      completed=int(run["valid"] and run["outcome"] == "complete"),
                      timed=int(run["ms"] is not None), ms=run["ms"] or 0, activeMs=run["activeMs"] or 0)
        counts.update({k: run[k] for k in COUNTS})
    summary = []
    for key, counts in sorted(groups.items()):
        rate = counts["completed"] / counts["valid"] if counts["valid"] else None
        summary.append({**dict(zip(GROUP, key)), **counts, "completionPerValidRun": rate})
    return {"groups": summary, "runs": runs, "attempts": attempts}


def files(paths):
    for path in paths:
        with path.open(encoding="utf-8-sig") as stream:
            yield from stream


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("jsonl", nargs="+", type=Path)
    parser.add_argument("--summary", action="store_true", help="output only the separate group totals")
    args = parser.parse_args()
    try:
        data = report(files(args.jsonl))
    except (ValueError, OSError) as exc:
        parser.error(str(exc))
    json.dump(data["groups"] if args.summary else data, sys.stdout, indent=2)
    print()
