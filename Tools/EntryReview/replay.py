"""Recompute event-level metrics without loading a host application."""
import argparse
from collections import Counter
import json
from math import isclose
from pathlib import Path

from acceptance import board, checked, digest, move
from entry import number, provenance, require


def rows(events):
    previous = -1
    require(isinstance(events, list) and events, "Missing event stream")
    for index, event in enumerate(events, 1):
        ms = event["ms"]
        require(type(ms) is int and ms >= previous, f"Bad clock at row {index}")
        previous = ms
        yield index, event["event"], ms, event


def pointer(events):
    """Recompute per-mode scores. Never count debug snapshots as shots."""
    runs = []
    active = None
    for i, kind, ms, e in rows(events):
        if kind == "start":
            require(active is None and e["mode"] in ("aim", "pursuit"))
            active = dict(mode=e["mode"], allowed=e["input"] == "mouse", issues=[])
            if not active["allowed"]:
                active["issues"].append(f"{i}_start_rejected")
            declared = e.get("declared")
            samples, errors, hits = [], [], []
            trials = set()
        else:
            require(active is not None, "Event outside a subtask")
            if kind in ("finish", "cancel"):
                active.update(channels=provenance(samples, declared), n=len(samples),
                              completed=kind == "finish", score=None)
                if samples and kind == "finish" and not active["issues"]:
                    active["score"] = (dict(hits=sum(hits), accuracy=sum(hits)/len(hits))
                                       if hits else dict(sample_mae=sum(errors)/len(errors)))
                runs.append(active)
                active = None
            elif kind in ("shot", "sample"):
                require((kind == "shot") == (active["mode"] == "aim"), "Mixed scoring modes")
                samples.append((ms, e.get("input", "unknown")))
                if kind == "sample":
                    require(number(e["error"]) >= 0)
                    errors.append(e["error"])
                else:
                    require(type(e["trial"]) is int and e["trial"] > 0)
                    require(number(e["distance"]) >= 0 and number(e["radius"]) > 0)
                    require(type(e["blocked"]) is bool and type(e["hit"]) is bool)
                    expected = e["distance"] <= e["radius"] and not e["blocked"]
                    if e["trial"] in trials or e["hit"] != expected:
                        active["issues"].append(f"{i}_duplicate_or_hit_mismatch")
                    trials.add(e["trial"])
                    hits.append(expected)
            else:
                raise ValueError("Unknown pointer event")
    require(active is None, "Unclosed pointer subtask")
    return runs


def sokoban(events):
    stats, pending, first, errors, samples = Counter(), None, [], [], []
    start = None
    decision = False
    for i, kind, ms, e in rows(events):
        if kind == "level":
            if pending is not None:
                errors.append(f"{i}_unmatched_input")
            pending, start, decision = None, ms, False
            first.append(None)
        elif kind == "request":
            require(start is not None)
            if pending is not None:
                errors.append(f"{i}_duplicate_request")
            pending = e["action"]
            require(pending in ("up", "down", "left", "right"))
            samples.append((ms, e.get("input", "unknown")))
            if not decision:
                first[-1], decision = ms-start, True
        elif kind == "result":
            if pending is None or pending != e["action"]:
                errors.append(f"{i}_unpaired_result")
                pending = None
                continue
            pending = None
            result = e["outcome"]
            require(result in ("walk", "push", "blocked_push", "wall"))
            stats[result] += 1
        elif kind == "undo":
            require(start is not None)
            samples.append((ms, e.get("input", "unknown")))
            stats["undo"] += 1
        elif kind == "complete":
            require(start is not None)
            stats["cleared"] += 1
            start = None
        else:
            raise ValueError("Unknown board event")
    if pending is not None:
        errors.append("unmatched_input")
    return dict(counters=dict(stats), first_decision_ms=first, issues=errors,
                channels=provenance(samples))


def claw(events):
    """Only an explicit terminal event can award a confirmed, completed trial."""
    errors, channels, outcomes = [], [], Counter()
    pending = done = cancelled = False
    trial = None
    seen = set()
    for i, kind, ms, e in rows(events):
        if done:
            errors.append(f"{i}_after_end")
            continue
        if kind == "trial":
            if pending or trial is not None or e["id"] in seen:
                errors.append(f"{i}_bad_trial_boundary")
            trial, pending = e["id"], False
            seen.add(trial)
        elif kind == "preview":
            if not pending and any(key in e for key in ("error", "outcome", "distance", "hit")):
                errors.append(f"{i}_early_disclosure")
        elif kind == "confirm":
            if trial is None or e["id"] != trial or pending:
                errors.append(f"{i}_unmatched_confirm")
                continue
            channels.append((ms, e.get("input", "unknown")))
            pending = True
        elif kind == "result":
            if trial is None or e["id"] != trial or not pending:
                errors.append(f"{i}_unconfirmed_result")
                continue
            require(e["outcome"] in ("success", "near", "miss"))
            require(type(e["hit"]) is bool)
            if e["hit"] != (e["outcome"] == "success"):
                errors.append(f"{i}_outcome_mismatch")
            outcomes[e["outcome"]] += 1
            trial, pending = None, False
        elif kind in ("finish", "cancel"):
            done, cancelled = True, kind == "cancel"
            if not cancelled and (trial is not None or not outcomes):
                errors.append(f"{i}_incomplete_trial")
        else:
            raise ValueError("Unknown claw event")
    return dict(confirmations=provenance(channels), outcomes=dict(outcomes), issues=errors,
                ended=done, cancelled=cancelled, awards=outcomes["success"]
                if done and not errors and not cancelled else 0)


def towers(events):
    """Replay top-piece movements against the preview and round target."""
    state = None
    completed, issues, preview, inputs = [], [], None, []
    for i, kind, ms, e in rows(events):
        if kind == "preview":
            require(state is None and preview is None)
            preview = e["goal"]
        elif kind == "level":
            require(state is None and e["game"] in ("hanoi", "london"))
            game, goal, state, capacity = e["game"], e["goal"], e["initial"], e["capacities"]
            level = len(completed)+1
            if (e["level"] != level or game != ("hanoi" if level < 4 else "london")
                    or preview != goal or state == goal):
                issues.append(f"{i}_order_or_goal")
            require(board(game, state, capacity) == board(game, goal, capacity))
            count = rejected = 0
            preview = None
        elif kind in ("place", "reject"):
            require(state is not None)
            if state == goal:
                issues.append(f"{i}_after_goal")
            inputs.append((ms, e.get("input", "unknown")))
            nxt = move(game, dict(capacities=capacity), state, e)
            if kind == "reject":
                rejected += 1
                if nxt is not None:
                    issues.append(f"{i}_legal_move_rejected")
            elif nxt is None or nxt[e["to"]][-1] != e["piece"]:
                issues.append(f"{i}_illegal_progress")
            else:
                count += 1
                state = nxt
        elif kind == "complete":
            require(state is not None)
            if (state != goal or count != e["moves"] or level != e["level"]
                    or rejected != e["illegal"]):
                issues.append(f"{i}_completion_mismatch")
            completed.append(dict(game=game, moves=count, rejected=rejected))
            state = None
        else:
            raise ValueError("Unknown tower event")
    if state is not None or preview is not None or len(completed) != 5:
        issues.append("missing_or_extra_round")
    return dict(levels=completed, issues=issues, channels=provenance(inputs))


def lock(events):
    """Verify displacement continuity and number of extracted pieces, not 3D geometry."""
    complete, issues = [], []
    offsets, removed, history = {}, set(), []
    total = None
    stats = Counter()
    for i, kind, _, e in rows(events):
        if kind == "level":
            require(total is None and type(e["pieces"]) is int and e["pieces"] > 0)
            total = e["pieces"]
            if e["level"] != len(complete)+1:
                issues.append(f"{i}_order")
        elif kind in ("partial", "extract"):
            require(total is not None)
            piece = e["piece"]
            require(type(piece) in (int, str))
            prev = offsets.get(piece, [0, 0, 0])
            require(len(e["before"]) == len(e["after"]) == 3)
            for x in e["before"]+e["after"]:
                number(x)
            if (piece in removed or not all(isclose(x, y, abs_tol=1e-5) for x, y in zip(prev, e["before"]))
                    or e["before"] == e["after"]):
                issues.append(f"{i}_discontinuity")
            history.append((piece, prev))
            offsets[piece] = e["after"]
            if kind == "extract":
                removed.add(piece)
        elif kind == "undo":
            require(total is not None)
            if not history or history[-1][0] != e["piece"]:
                issues.append(f"{i}_bad_undo")
            else:
                piece, previous = history.pop()
                offsets[piece] = previous
                removed.discard(piece)
        elif kind in ("reset", "complete"):
            require(total is not None)
            if kind == "complete":
                if e["level"] != len(complete)+1 or len(removed) != total or len(offsets) != total:
                    issues.append(f"{i}_incomplete")
                complete.append(len(removed))
                total = None
            offsets, removed, history = {}, set(), []
        else:
            raise ValueError("Unknown lock event")
        stats[kind] += 1
    if total is not None or len(complete) != 5:
        issues.append("missing_or_extra_level")
    return dict(extractions=complete, counters=dict(stats), issues=issues)


def traffic(events):
    """Recompute recorded collision geometry and goal crossings using the recorded seed."""
    checks, issues = [], []
    level = None
    last_position = None
    for i, kind, ms, e in rows(events):
        if kind == "level":
            require(type(e["seed"]) is int)
            level = dict(seed=e["seed"], contacts=[], goal=None)
            checks.append(level)
            target, last_position = number(e["finish"]), None
        elif kind == "motion":
            require(level is not None)
            last_position = number(e["position"])
        elif kind == "collision":
            require(level is not None)
            x = number(e["position"])
            width, depth = number(e["half_width"]), number(e["half_depth"])
            lo, hi = map(number, e["lane"])
            length = number(e["vehicle_length"])
            require(min(width, depth, length) > 0 and lo < hi)
            hit = x+width > lo and x-width < hi and abs(number(e["vehicle_offset"])) <= length/2+depth
            level["contacts"].append(dict(ms=ms, overlaps=hit))
            if not hit:
                issues.append(f"{i}_collision_mismatch")
        elif kind == "goal":
            require(level is not None)
            level["goal"] = last_position is not None and last_position >= target
            if not level["goal"]:
                issues.append(f"{i}_goal_without_crossing")
        else:
            raise ValueError("Unknown traffic event")
    return dict(attempts=checks, issues=issues)


HANDLERS = dict(traffic=traffic, pointer=pointer, sokoban=sokoban, claw=claw, towers=towers, lock=lock)

if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("root", type=Path)
    args = p.parse_args()
    path = checked(args.root, "events.json")
    doc = json.loads(path.read_bytes())
    require(doc["schema"] == "replay/1" and doc["source"] in ("fixture", "export"))
    report = HANDLERS[doc["game"]](doc["events"])
    print(json.dumps(dict(sha256=digest(path), source=doc["source"], result=report,
                          device_acceptance="NOT_TESTED"), ensure_ascii=False, allow_nan=False, indent=2))
