"""Re-score IntentStudy logs with and without consecutive confirmations. Python 3.10+."""

import argparse
import csv
import gzip
import hashlib
import io
import json
import random
from collections import Counter, defaultdict
from itertools import product
from pathlib import Path
from statistics import median

from guard import FIRST, LIMIT, clock, replay, require, validate

DOCS = Path(__file__).resolve().parents[3] / "Docs/R5Rehab12"
SOURCE = DOCS / "IntentStudy/trials.csv.gz"
TARGET = DOCS / "IntentGuard"
NORMAL = ("grip", "idle")
DESIGN = {
    "old": (range(5000, 5048), NORMAL),
    "new": (range(10000, 11024), NORMAL),
    "jitter": (range(12000, 12256), NORMAL),
    "drift": (range(12000, 12256), NORMAL),
    "negative": (range(13000, 13256), ("open_only", "close_only", "reversed")),
}
MODELS = ("r4", "spatial", "network", "linear_filter", "filtered")
ARMS = ("off", "fixed50")


def verify_key(row):
    group, seed, kind, model, arm = (
        row[k] for k in ("cohort", "seed", "kind", "model", "arm")
    )
    require(
        group in DESIGN
        and int(seed) in DESIGN[group][0]
        and kind in DESIGN[group][1]
        and model in MODELS
        and arm in ARMS,
        "unexpected study key",
    )
    require(len(row["commands"]) == (26 if group == "drift" else 27), "command count")
    return group, int(seed), kind, model, arm


def score(row, run):
    # Evaluation is downstream of both replays. References outside the action window are unused.
    def bounds(cmd):
        return tuple(int(row[cmd + "_" + edge]) for edge in ("start", "end"))

    a, b = bounds("close")
    c, d = bounds("open")
    expected = "".join(
        "C" if a < t <= b else "O" if c < t <= d else "R"
        for t in map(clock, range(FIRST, LIMIT))
    )
    require(
        row["reference"][FIRST:LIMIT] == expected, "action-window annotation mismatch"
    )
    closes = run.actions[::2]
    opens = run.actions[1::2]
    wc = [i for i in closes if not a < clock(i) <= b]
    wo = [i for i in opens if not c < clock(i) <= d]
    correct = (
        run.placed
        and len(run.actions) == 2
        and not wc
        and not wo
        and row["kind"] == "grip"
    )
    # Absence means no action in the appropriate reference phase, including early termination.
    return {
        "strict": correct,
        "placed": run.placed,
        "held_reject": run.held_reject,
        "any_close": bool(closes),
        "wrong_close": bool(wc),
        "wrong_open": bool(wo),
        "wrong_release": bool(set(wo).intersection(run.releases)),
        "wrong_trial": bool(wc or wo),
        "wrong_actions": len(wc) + len(wo),
        "no_timely_close": a < b and len(closes) == len(wc),
        "no_timely_open": c < d and len(opens) == len(wo),
        "actions": len(run.actions),
        "rejects": run.rejects,
        "decisions": run.decisions,
    }


def text_times(indices):
    return "|".join(str(clock(i)) for i in indices)


def reason(run, metrics):
    if run.placed:
        return "strict" if metrics["strict"] else "placed_wrong"
    if run.held_reject:
        return "held_reject"
    if not run.actions:
        return "no_close"
    return "unfinished" if run.contact else "miss"


def verify_baseline(row, run, metrics):
    fields = {
        "actions_ms": text_times(run.actions),
        "contact_ms": text_times(run.contact[:1]),
        "release_ms": text_times(run.releases[:1]),
        "outcome": reason(run, metrics),
        "halt_ms": "" if run.placed else clock(run.decisions - 1),
        "decisions": run.decisions,
        "rejects": run.rejects,
        "placed": int(run.placed),
        "strict": int(metrics["strict"]),
        "wrong_actions": metrics["wrong_actions"],
    }
    for name, value in fields.items():
        require(row[name] == str(value), f"baseline mismatch {row['seed']} {name}")


def analyze(row):
    commands, offset, arm = row["commands"], int(row["offset_mm"]), row["arm"]
    baseline, guarded = [replay(commands, offset, arm, p) for p in (False, True)]
    for paired, run in [(False, baseline), (True, guarded)]:
        validate(commands, offset, arm, paired, run)
    before, after = [score(row, r) for r in (baseline, guarded)]
    verify_baseline(row, baseline, before)
    pair = {
        "strict_gained": after["strict"] and not before["strict"],
        "strict_lost": before["strict"] and not after["strict"],
        "strict_both": before["strict"] and after["strict"],
        "new_wrong": after["wrong_trial"] and not before["wrong_trial"],
        "removed_wrong": before["wrong_trial"] and not after["wrong_trial"],
        "new_abort": guarded.held_reject and not baseline.held_reject,
        "removed_abort": baseline.held_reject and not guarded.held_reject,
        "longer_prefix": guarded.decisions > baseline.decisions,
        "acts_in_extension": any(i >= baseline.decisions for i in guarded.actions),
        "strict_in_extension": after["strict"]
        and any(i >= baseline.decisions for i in guarded.actions),
    }
    # The baseline-success losses are mutually exclusive. Report them even when the
    # net number of strict completions increased.
    loss = reason(guarded, after) if pair["strict_lost"] else ""
    for category in ("held_reject", "no_close", "unfinished", "placed_wrong"):
        pair["loss_" + category] = loss == category
    pair["reject_after_one_open"] = (
        guarded.held_reject
        and FIRST <= guarded.decisions - 2 < LIMIT
        and commands[guarded.decisions - 2] == "O"
    )
    delta = ()
    if pair["strict_both"]:
        delta = tuple(
            clock(g) - clock(b) for g, b in zip(guarded.actions, baseline.actions)
        )
        require(min(delta) >= 200, "unexpected paired latency")
    counts = {k: int(v) for k, v in pair.items()}
    for label, metrics in (("base", before), ("two", after)):
        counts.update({label + "_" + k: int(v) for k, v in metrics.items()})
    return counts, delta, baseline, guarded


def example(row, label, runs):
    result = {
        "event": label,
        "seed": row["seed"],
        "kind": row["kind"],
        "commands": row["commands"],
        "reference_1400_to_5600": row["reference"][FIRST:LIMIT],
        "offset_mm": row["offset_mm"],
    }
    for mode, run in zip(("base", "two"), runs):
        result[mode + "_actions_ms"] = text_times(run.actions)
        result[mode + "_reason"] = reason(run, score(row, run))
        result[mode + "_end_ms"] = clock(run.decisions - 1)
    return result


def totals(key, count, delays):
    row = dict(zip(("cohort", "kind", "model", "arm"), key))
    row.update(count)
    require(
        count["strict_both"] + count["strict_gained"] == count["two_strict"]
        and count["strict_both"] + count["strict_lost"] == count["base_strict"]
        and count["strict_both"] == len(delays),
        "paired counts",
    )
    require(
        sum(v for k, v in count.items() if k.startswith("loss_"))
        == count["strict_lost"],
        "unclassified strict loss",
    )
    require(
        count["base_wrong_trial"] + count["new_wrong"] - count["removed_wrong"]
        == count["two_wrong_trial"],
        "unpaired errors",
    )
    require(
        count["base_held_reject"] + count["new_abort"] - count["removed_abort"]
        == count["two_held_reject"],
        "unpaired rejection",
    )
    for j, command in enumerate(("close", "open")):
        values = sorted(pair[j] for pair in delays)
        row[command + "_delta_p50_ms"] = median(values) if values else ""
        row[command + "_delta_p95_ms"] = (
            values[(95 * len(values) - 1) // 100] if values else ""
        )
        row[command + "_delta_max_ms"] = values[-1] if values else ""
    return row


def aggregate(rows):
    counts = defaultdict(Counter)
    delays = defaultdict(list)
    examples = []
    selected = set()
    seen, offsets, labels, emitted = set(), {}, {}, {}
    for row in rows:
        identity = verify_key(row)
        require(identity not in seen, "duplicate row")
        seen.add(identity)
        group, seed, kind, model, arm = identity
        key = group, kind, model, arm
        require(
            offsets.setdefault(seed, row["offset_mm"]) == row["offset_mm"],
            "offset mismatch",
        )
        label = tuple(
            row[c] for c in ("close_start", "close_end", "open_start", "open_end")
        )
        require(labels.setdefault(identity[:3], label) == label, "label mismatch")
        require(
            emitted.setdefault(identity[:4], row["commands"]) == row["commands"],
            "assistance mismatch",
        )
        metrics, delta, base, two = analyze(row)
        counts[key]["n"] += 1
        counts[key].update(metrics)
        if delta:
            delays[key].append(delta)
        if key == ("new", "grip", "filtered", "fixed50"):
            tags = (
                "strict_gained",
                "strict_lost",
                "removed_wrong",
                "new_wrong",
                "new_abort",
                "strict_in_extension",
            )
            first = [t for t in tags if metrics[t] and t not in selected]
            if first:
                examples.append(example(row, "|".join(first), (base, two)))
                selected.update(first)
    expected = (
        sum(len(ids) * len(kinds) for ids, kinds in DESIGN.values())
        * len(MODELS)
        * len(ARMS)
    )
    require(expected == len(seen) == 39360, "incomplete study")
    table = []
    for group, (_, kinds) in DESIGN.items():
        for kind, model, arm in product(kinds, MODELS, ARMS):
            key = group, kind, model, arm
            table.append(totals(key, counts[key], delays[key]))
    return table, examples


def serialize(table):
    out = io.StringIO(newline="")
    writer = csv.DictWriter(out, fieldnames=list(table[0]), lineterminator="\n")
    writer.writeheader()
    writer.writerows(table)
    return out.getvalue()


def paired_description(row):
    """Paired exploratory interval on strict completions in new/filtered/fixed50 only."""
    n = row["n"]
    gained, lost = row["strict_gained"], row["strict_lost"]
    # One paired ternary difference per seed. The order does not affect the sampling law.
    differences = [1] * gained + [-1] * lost + [0] * (n - gained - lost)
    rng = random.Random(523)
    samples = sorted(sum(rng.choices(differences, k=n)) for _ in range(10000))
    return {
        "n": n,
        "strict_difference_pp": round(100 * (gained - lost) / n, 3),
        "paired_bootstrap_95_pp": [round(100 * samples[i] / n, 3) for i in (249, 9749)],
    }


def generate(source):
    data = source.read_bytes()
    if source.suffix == ".gz":
        data = gzip.decompress(data)
    table, samples = aggregate(csv.DictReader(io.StringIO(data.decode("utf-8"))))
    focus = next(
        r
        for r in table
        if (r["cohort"], r["kind"], r["model"], r["arm"])
        == ("new", "grip", "filtered", "fixed50")
    )
    manifest = {
        "source": "synthetic_only",
        "analysis": "exploratory_offline",
        "new_grip_filtered_fixed50": paired_description(focus),
        "trial_csv_sha256": hashlib.sha256(data).hexdigest(),
        "rows": sum(r["n"] for r in table),
        "groups": len(table),
        "baseline_verified_rows": sum(r["n"] for r in table),
        "two_verified_rows": sum(r["n"] for r in table),
        "baseline_held_reject": sum(r["base_held_reject"] for r in table),
        "two_held_reject": sum(r["two_held_reject"] for r in table),
        "two_actions": sum(r["two_actions"] for r in table),
    }
    return {
        "summary.csv": serialize(table),
        "examples.csv": serialize(samples),
        "manifest.json": json.dumps(manifest, indent=2, sort_keys=True) + "\n",
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path", nargs="?", type=Path, default=SOURCE)
    parser.add_argument(
        "--output",
        type=Path,
        help="write into a new or empty directory instead of verifying",
    )
    args = parser.parse_args()
    if (
        args.output
        and args.output.exists()
        and (not args.output.is_dir() or any(args.output.iterdir()))
    ):
        parser.error("--output must name a new or empty directory")
    files = generate(args.path)
    for name, text in files.items():
        if args.output:
            args.output.mkdir(exist_ok=True, parents=True)
            with (args.output / name).open("xb") as destination:
                destination.write(text.encode("utf-8"))
        else:
            require(
                (TARGET / name).read_text(encoding="utf-8") == text,
                "evidence drift: " + name,
            )
    print(files["manifest.json"], end="")


if __name__ == "__main__":
    main()
