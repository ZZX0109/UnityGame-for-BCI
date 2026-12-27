"""Independent read-only G17 and G18 evidence audit. No host execution or deployment."""
import argparse
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path, PureWindowsPath
import re
import stat

from entry import GAMES, require

PUZZLES = ("hanoi", "london", "luban")


def checked(root, name, directory=False):
    """Refuse symlinks, special files, absolute paths and platform aliases."""
    root = Path(root)
    require(root.is_dir() and not root.is_symlink(), "Choose a real evidence directory")
    root = root.resolve(strict=True)
    require(isinstance(name, str) and name and not any(x in name for x in ("\\", ":", "\0"))
            and not PureWindowsPath(name).anchor, "Invalid evidence path")
    path = root
    for part in name.split("/"):
        require(part not in ("", ".", "..") and not part.endswith((" ", ".")) and
                not PureWindowsPath(part).is_reserved(), "Unsafe path component")
    for part in name.split("/"):
        path /= part
        require(not path.is_symlink() and not getattr(path, "is_junction", lambda: False)(),
                "Links are not accepted")
        require(path.resolve(strict=True).is_relative_to(root), "Evidence escapes its directory")
    info = path.stat()
    require(stat.S_ISDIR(info.st_mode) if directory else
            stat.S_ISREG(info.st_mode) and info.st_nlink == 1, "Expected regular evidence")
    return path


def digest(path):
    h = sha256()
    with path.open("rb") as f:
        for block in iter(lambda: f.read(1024 * 1024), b""):
            h.update(block)
    return h.hexdigest()


def inventory(root, folder):
    base = checked(root, folder, True)
    files = {}

    def walk(directory):
        for child in sorted(directory.iterdir()):
            rel = child.relative_to(base).as_posix()
            is_dir = stat.S_ISDIR(child.lstat().st_mode)
            path = checked(base, rel, is_dir)
            if is_dir:
                walk(path)
            else:
                files[rel] = digest(path)

    walk(base)
    require(len({k.casefold() for k in files}) == len(files), "Ambiguous inventory")
    return files


def compare(before, after):
    return dict(added=sorted(after.keys()-before.keys()), removed=sorted(before.keys()-after.keys()),
                modified=sorted(k for k in before.keys() & after.keys() if before[k] != after[k]))


def release(doc, root):
    """Compare four fixed, independently captured trees, never write to them."""
    snapshots = {name: inventory(root, name) for name in ("baseline", "candidate", "installed", "restored")}
    changes = compare(snapshots["baseline"], snapshots["candidate"])
    installed = compare(snapshots["candidate"], snapshots["installed"])
    rollback = compare(snapshots["baseline"], snapshots["restored"])
    issues = [f"{name}_empty" for name, files in snapshots.items() if not files]
    if any(installed.values()):
        issues.append("install_mismatch")
    if any(rollback.values()):
        issues.append("rollback_mismatch")
    if not any(changes.values()):
        issues.append("unchanged_candidate")
    steps = ("load", "pause", "resume", "stop", "exit")
    progress = {k: [] for k in GAMES}
    current = None
    graphics = audio = False
    previous = -1
    for row, e in enumerate(doc["events"], 1):
        t = e["ms"]
        require(type(t) is int and t >= 0 and t > previous, "Event clock reversal or duplicate")
        previous = t
        game, kind = e.get("game"), e["event"]
        if e.get("ok") is not True:
            issues.append(f"row_{row}_not_confirmed")
        if kind in ("install", "rollback"):
            if (game is not None or (kind == "install" and row != 1) or
                    (kind == "rollback" and (current is not None or row != len(doc["events"])))):
                issues.append(f"row_{row}_bad_boundary")
            continue
        require(game in GAMES and kind in steps, "Unknown entry or lifecycle event")
        if kind == "load":
            if current is not None:
                issues.append(f"row_{row}_overlap")
            current = game
            if e.get("dependencies") is not True:
                issues.append(f"{game}_dependencies")
            if game == "luban":
                graphics, audio = e.get("graphics") is True, e.get("audio") is True
        if current != game:
            issues.append(f"row_{row}_wrong_entry")
        progress[game].append(kind)
        if kind == "exit":
            current = None
    if not doc["events"] or doc["events"][0]["event"] != "install" or doc["events"][-1]["event"] != "rollback":
        issues.append("missing_install_or_rollback")
    for game, events in progress.items():
        if tuple(events) != steps:
            issues.append(f"{game}_incomplete_or_repeated")
    if not graphics or not audio:
        issues.append("luban_media_unconfirmed")
    return dict(inventories=snapshots, changes=changes, installed=installed, rollback=rollback,
                entry_steps=progress, issues=issues)


def state_key(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), allow_nan=False)


def board(game, state, capacities):
    require(isinstance(state, list) and len(state) == len(capacities) >= 3)
    tokens = []
    for stack, limit in zip(state, capacities):
        require(type(limit) is int and limit > 0 and isinstance(stack, list) and len(stack) <= limit)
        require(all(type(i) is int and i > 0 for i in stack))
        if game == "hanoi":
            require(stack == sorted(stack, reverse=True), "Hanoi disk order")
        tokens.extend(stack)
    require(tokens and len(tokens) == len(set(tokens)), "Missing or duplicate piece")
    return sorted(tokens)


def move(game, spec, state, event):
    if game == "luban":
        # The independent reviewer supplies a directed graph of collision-free
        # states. We verify membership, never infer geometry from a log flag.
        return next((edge[2] for edge in spec["edges"]
                     if edge[:2] == [state, event["action"]]), None)
    a, b = event["from"], event["to"]
    require(type(a) is int and type(b) is int)
    if not (0 <= a < len(state) and 0 <= b < len(state)) or a == b or not state[a]:
        return None
    if (len(state[b]) >= spec["capacities"][b] or
            game == "hanoi" and state[b] and state[a][-1] > state[b][-1]):
        return None
    result = [stack[:] for stack in state]
    result[b].append(result[a].pop())
    return result


def audit_level(game, spec, row, channel, target_hash):
    state = spec["initial"]
    goal = spec["goal"]
    require(state != goal, "Goal already reached")
    if game != "luban":
        require(board(game, state, spec["capacities"]) == board(game, goal, spec["capacities"]))
    else:
        seen = set()
        for edge in spec["edges"]:
            require(isinstance(edge, list) and len(edge) == 3 and all(isinstance(k, str) and k for k in edge))
            require(tuple(edge[:2]) not in seen and edge[0] != edge[2], "Ambiguous interlock edge")
            seen.add(tuple(edge[:2]))
    issues, history, counts = [], [], Counter()
    if type(row["level"]) is not int or row["level"] != spec["level"] or row.get("goal_sha256") != target_hash:
        issues.append("wrong_order_or_goal")
    progress = 0
    for n, e in enumerate(row["steps"], 1):
        def flag(why):
            issues.append(f"step_{n}_{why}")
        if progress:
            flag("after_completion")
        if e["input"] != channel:
            flag("input_changed")
        if state_key(e["before"]) != state_key(state):
            flag("discontinuity")
        kind = e["event"]
        if kind == "move":
            nxt = move(game, spec, state, e)
            if nxt is None:
                counts["illegal"] += 1
            else:
                history.append(state)
                state = nxt
                counts["moved"] += 1
                if counts["illegal"] and counts["misclick"]:
                    counts["recovered"] += 1
        elif kind == "undo":
            if history:
                state = history.pop()
                counts["undo"] += 1
            else:
                counts["empty_undo"] += 1
        elif kind == "reload":
            if history or counts["undo"]:
                counts["reload"] += 1
        elif kind == "misclick":
            counts["misclick"] += 1
        else:
            raise ValueError("Unknown puzzle action")
        progress = int(state == goal)
        if state_key(e["after"]) != state_key(state) or type(e["complete"]) is not bool or e["complete"] != bool(progress):
            flag("illegal_progress_or_state")
    if not progress:
        issues.append("goal_missing")
    if not counts["recovered"] or not counts["misclick"]:
        issues.append("missing_negative_case")
    if game == "luban" and not (counts["undo"] and counts["reload"]):
        issues.append("missing_reassembly_or_undo")
    return dict(game=game, channel=channel, level=spec["level"], goal_sha256=target_hash,
                counters=dict(counts), issues=issues)


def puzzles(doc, root):
    alternate = doc["alternate"]
    require(alternate in ("keyboard", "host", "bci") and doc.get("alternate_authorized") is True,
            "Declare one authorized alternate channel")
    runs, issues, reviews = {}, [], []
    for run in doc["runs"]:
        key = (run["game"], run["input"])
        require(key[0] in PUZZLES and key[1] in ("mouse", alternate) and key not in runs,
                "Unknown or duplicate puzzle run")
        runs[key] = run["levels"]
    combined = doc.get("layout") == "combined"
    if combined:
        for channel in ("mouse", alternate):
            sequence = [run["game"] for run in doc["runs"]
                        if run["input"] == channel and run["game"] != "luban"]
            if sequence != ["hanoi", "london"]:
                issues.append(f"tower_{channel}_order")
    require(doc.get("layout", "separate") in ("separate", "combined"))
    for game in PUZZLES:
        levels = doc["reference"][game]
        order = {"hanoi": [1, 2, 3], "london": [4, 5]}.get(game) if combined else None
        order = order or [1, 2, 3, 4, 5]
        require(all(type(s["level"]) is int for s in levels) and
                [s["level"] for s in levels] == order, "Incorrect reference order")
        hashes = []
        for spec in levels:
            actual = digest(checked(root, spec["image"]))
            require(actual == spec["sha256"], "Reference image does not match")
            hashes.append(actual)
        for channel in ("mouse", alternate):
            rows = runs.get((game, channel), [])
            if len(rows) != len(order):
                issues.append(f"{game}_{channel}_incomplete")
            for spec, row, target in zip(levels, rows, hashes):
                review = audit_level(game, spec, row, channel, target)
                reviews.append(review)
                if review["issues"]:
                    issues.append(f"{game}_{channel}_level_{spec['level']}")
    return dict(reviews=reviews, issues=issues)


def audit(root):
    root = Path(root)
    require(not root.resolve().is_relative_to(Path(__file__).resolve().parents[2]),
            "Place evidence outside the source repository")
    manifest = checked(root, "audit.json")
    data = manifest.read_bytes()
    doc = json.loads(data)
    require(doc["source"] in ("fixture", "export") and re.fullmatch("[0-9a-f]{40}", doc["revision"]))
    require(doc["schema"] in ("puzzle-review/1", "release-review/1"))
    try:
        result = (puzzles if doc["schema"] == "puzzle-review/1" else release)(doc, root)
    except FileNotFoundError:
        return dict(source=doc["source"], revision=doc["revision"], manifest_sha256=sha256(data).hexdigest(),
                    device_acceptance="NOT_TESTED", offline="INCOMPLETE", issues=["missing_evidence"])
    # A locally consistent manifest is not target-environment acceptance.
    return dict(source=doc["source"], schema=doc["schema"], revision=doc["revision"],
                manifest_sha256=sha256(data).hexdigest(), device_acceptance="NOT_TESTED",
                offline="ISSUES" if result["issues"] else "CONSISTENT", **result)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    args = parser.parse_args()
    print(json.dumps(audit(args.root), ensure_ascii=False, indent=2, allow_nan=False))
