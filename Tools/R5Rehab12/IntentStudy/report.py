"""Re-score every observed decision sequence independently of the C# task. No ML dependencies."""

import argparse
import csv
import gzip
import hashlib
import io
import json
import math
import random
import statistics
from collections import Counter, defaultdict
from pathlib import Path

METHODS = ("r4", "spatial", "network", "linear_filter", "filtered")
ARMS = ("off", "fixed50")
NORMAL = ("grip", "idle")
DESIGN = {
    "old": (range(5000, 5048), NORMAL),
    "new": (range(10000, 11024), NORMAL),
    "jitter": (range(12000, 12256), NORMAL),
    "drift": (range(12000, 12256), NORMAL),
    "negative": (range(13000, 13256), ("open_only", "close_only", "reversed")),
}
OUTCOMES = ("strict", "placed_wrong", "held_reject", "miss", "no_close", "unfinished")
FACTORS = ("clean", "interference", "compressed", "both")
DEFAULT = Path(__file__).resolve().parents[3] / "Docs/R5Rehab12/IntentStudy"


def need(ok, context):
    if not ok:
        raise ValueError(context)


def interval(row):
    return tuple(
        int(row[k]) for k in ("close_start", "close_end", "open_start", "open_end")
    )


def verify(row):
    """Independent state machine for the two assistance levels at 200 ms cadence."""
    a, b, c, d = interval(row)
    offset = abs(int(row["offset_mm"]))
    commands = row["commands"]
    possible = offset <= (10 if row["arm"] == "off" else 20)
    need(
        offset <= 25
        and len(commands) == (26 if row["cohort"] in ("drift", *FACTORS) else 27)
        and set(commands) <= set("RCO?"),
        "stream format",
    )
    reference = "".join(
        "C" if a < t <= b else "O" if c < t <= d else "R"
        for t in range(1000, 1000 + len(commands) * 200, 200)
    )
    need(
        row["reference"][:24] == reference[:24]
        and len(row["reference"]) == len(reference),
        "annotation",
    )
    actions = []
    holding = placed = closed = False
    contact = release = ""
    rejects = wrong = 0
    for i, cmd in enumerate(commands[:26]):
        t = 1000 + i * 200
        if cmd == "?":
            rejects += 1
            if holding:
                break
        if 1300 <= t < 5800 and cmd == ("O" if closed else "C"):
            actions.append(str(t))
            wrong += cmd != reference[i]
            closed = not closed
            if closed:
                placed = False
                holding = possible
                if holding and not contact:
                    contact = str(t)
            elif holding:
                placed = True
                holding = False
                if not release:
                    release = str(t)
    rejected = holding and commands[i] == "?"
    strict = placed and len(actions) == 2 and not wrong and row["kind"] == "grip"
    reason = (
        "strict"
        if strict
        else "placed_wrong"
        if placed
        else "held_reject"
        if rejected
        else "no_close"
        if not actions
        else "miss"
        if not possible
        else "unfinished"
    )
    expected = {
        "actions_ms": "|".join(actions),
        "wrong_actions": wrong,
        "decisions": i + 1,
        "rejects": rejects,
        "halt_ms": "" if placed else t,
        "contact_ms": contact,
        "release_ms": release,
        "placed": int(placed),
        "strict": int(strict),
        "outcome": reason,
    }
    for k, v in expected.items():
        need(row[k] == str(v), (row["seed"], row["model"], row["arm"], k, row[k], v))
    changes = tuple(
        int(row[k])
        for k in (
            "score_changes",
            "raw_below_filtered_above",
            "filtered_below_raw_above",
        )
    )
    need(all(0 <= n <= len(commands) for n in changes), "score audit")
    if row["model"] not in ("filtered", "linear_filter", "tuned_bands", "joint_fit"):
        need(not any(changes), "unexpected filter")
    return changes


def check(rows, audit, secondary=""):
    if secondary == "offsets":
        design = {
            "variable": (range(18000, 18128), NORMAL),
            "dc": (range(18000, 18128), NORMAL),
            "negative": (range(19000, 19128), DESIGN["negative"][1]),
        }
        methods = ("filtered", "tuned_bands", "joint_fit")
        need(len(rows) == 5376, "incomplete DC and control trials")
    elif secondary == "factors":
        design = {name: (range(17000, 17256), NORMAL) for name in FACTORS}
        methods = ("filtered", "tuned_bands")
        need(len(rows) == 8192, "incomplete drift analysis")
    elif secondary == "transfer":
        design = {
            "bridge": (range(15000, 15256), NORMAL),
            "variable": (range(16000, 16256), NORMAL),
        }
        methods = ("r4", "refit", "spatial", "linear_filter", "filtered", "tuned_bands")
        need(len(rows) == 12288, "incomplete transfer controls")
    else:
        need(not secondary, "unknown experiment")
        design, methods = DESIGN, METHODS
        need(len(rows) == 39360 and len(audit) == 48, "incomplete study or audit")
    groups = defaultdict(list)
    offsets = {}
    idx = 0
    for cohort, (ids, kinds) in design.items():
        for seed in ids:
            for kind in kinds:
                truth = None
                raw = {}
                for model in methods:
                    previous = None
                    for arm in ARMS:
                        r = rows[idx]
                        idx += 1
                        need(
                            (
                                r["cohort"],
                                int(r["seed"]),
                                r["kind"],
                                r["model"],
                                r["arm"],
                            )
                            == (cohort, seed, kind, model, arm),
                            "identity/order",
                        )
                        need(
                            offsets.setdefault(seed, r["offset_mm"]) == r["offset_mm"],
                            "offset",
                        )
                        values = interval(r)
                        if truth is None:
                            truth = values
                        need(values == truth, "unpaired labels")
                        if kind == "idle":
                            need(values == (0, 0, 0, 0), "idle signal")
                        if kind == "grip":
                            a, b, c, d = values
                            need(980 <= a < b < c < d, "grip signal")
                            if cohort in ("old", "new", "bridge", "variable", "dc"):
                                need(
                                    values == (1000, 3000, 4000, 6000),
                                    "baseline schedule",
                                )
                        if cohort == "negative":
                            need(
                                values
                                == {
                                    "open_only": (0, 0, 1000, 6500),
                                    "close_only": (1000, 6500, 0, 0),
                                    "reversed": (4000, 6000, 1000, 3000),
                                }[kind],
                                "negative schedule",
                            )
                        changes = verify(r)
                        pair = (r["commands"], changes)
                        if previous is not None:
                            need(pair == previous, "assistance leaked into decisions")
                        previous = pair
                        raw[model] = r["commands"]
                        if model in ("linear_filter", "filtered") and not secondary:
                            x = raw[
                                "spatial" if model == "linear_filter" else "network"
                            ]
                            y = raw[model]
                            need(
                                sum(a == "?" and b != "?" for a, b in zip(x, y))
                                == changes[1]
                                and sum(a != "?" and b == "?" for a, b in zip(x, y))
                                == changes[2],
                                "score threshold disagreement",
                            )
                        if (cohort, kind, model, arm) == (
                            "old",
                            "grip",
                            "r4",
                            "fixed50",
                        ):
                            ref = audit[str(seed)]
                            for k, j in [
                                ("contact_ms", "contact_ms"),
                                ("release_ms", "release_ms"),
                                ("strict", "matched"),
                                ("placed", "placed"),
                                ("rejects", "rejects"),
                                ("decisions", "decisions"),
                                ("offset_mm", "offset_mm"),
                            ]:
                                need(
                                    r[k] == ref[j].split("|")[0],
                                    (seed, k, "historical audit"),
                                )
                            need(
                                r["actions_ms"]
                                == "|".join(
                                    s.split("@")[-1]
                                    for s in ref["action_ms"].split("|")
                                ),
                                "historical actions",
                            )
                        groups[cohort, kind, arm, model].append(r)
    return groups


def wilson(k, n):
    z = 1.95996398454
    mid = (k + z * z / 2) / (n + z * z)
    half = z * math.sqrt(k * (n - k) / n + z * z / 4) / (n + z * z)
    return [round(max(0, mid - half) * 100, 3), round(min(1, mid + half) * 100, 3)]


def summary(key, rows):
    cohort, kind, arm, model = key
    counts = Counter(r["outcome"] for r in rows)

    def total(col):
        return sum(int(r[col]) for r in rows)

    eligible = [
        r["commands"][2:24] for r in rows
    ]  # all 1400..5600 ms, including after early stops
    refs = [r["reference"][2:24] for r in rows]
    action_pairs = [
        (
            int(r["actions_ms"].split("|")[0]) - int(r["close_start"]),
            int(r["actions_ms"].split("|")[1]) - int(r["open_start"]),
        )
        for r in rows
        if r["strict"] == "1"
    ]

    def median_delay(j):
        return statistics.median(p[j] for p in action_pairs) if action_pairs else ""

    return dict(
        cohort=cohort,
        kind=kind,
        arm=arm,
        model=model,
        n=len(rows),
        **{k: counts[k] for k in OUTCOMES},
        placed=total("placed"),
        reachable=sum(
            abs(int(r["offset_mm"])) <= (10 if arm == "off" else 20) for r in rows
        ),
        any_action=sum(bool(r["actions_ms"]) for r in rows),
        any_release=sum(bool(r["release_ms"]) for r in rows),
        wrong_close=sum(
            any(
                int(t) <= int(r["close_start"]) or int(t) > int(r["close_end"])
                for t in r["actions_ms"].split("|")[::2]
                if t
            )
            for r in rows
        ),
        wrong_open=sum(
            any(
                int(t) <= int(r["open_start"]) or int(t) > int(r["open_end"])
                for t in r["actions_ms"].split("|")[1::2]
                if t
            )
            for r in rows
        ),
        wrong_trial=sum(int(r["wrong_actions"]) > 0 for r in rows),
        multiple=sum(r["actions_ms"].count("|") >= 2 for r in rows),
        decisions=total("decisions"),
        rejects=total("rejects"),
        raw_low_now_accepted=total("raw_below_filtered_above"),
        raw_accepted_now_low=total("filtered_below_raw_above"),
        filtered_changes=total("score_changes"),
        signal_decisions=sum(len(r["commands"]) for r in rows),
        window_correct=sum(
            a == b for x, y in zip(eligible, refs) for a, b in zip(x, y)
        ),
        window_count=sum(map(len, eligible)),
        signal_any_close=sum("C" in x for x in eligible),
        signal_any_open=sum("O" in x for x in eligible),
        close_delay_ms=median_delay(0),
        open_delay_ms=median_delay(1),
    )


def compare(old, new):
    n = len(new)
    need([r["seed"] for r in old] == [r["seed"] for r in new], "unmatched")
    deltas = [int(b["strict"]) - int(a["strict"]) for a, b in zip(old, new)]
    rng = random.Random(52)
    draws = sorted(sum(rng.choices(deltas, k=n)) for _ in range(10000))
    return {
        "pairs": n,
        "improved": deltas.count(1),
        "regressed": deltas.count(-1),
        "unchanged": deltas.count(0),
        "difference_pp": round(100 * sum(deltas) / n, 3),
        "paired_bootstrap_95_pp": [round(draws[i] * 100 / n, 3) for i in (249, 9749)],
        "baseline_strict_wilson95_pct": wilson(sum(int(r["strict"]) for r in old), n),
        "filtered_strict_wilson95_pct": wilson(sum(int(r["strict"]) for r in new), n),
    }


def estimate_changes(raw, filtered):
    """Separate changes on the full signal from actions consumed before a C# stop."""
    counts = Counter()
    for a, b in zip(raw, filtered, strict=True):
        need(a["seed"] == b["seed"], "score pair")
        times = {int(ms) for ms in b["actions_ms"].split("|") if ms}
        for i, (before, after) in enumerate(
            zip(a["commands"], b["commands"], strict=True)
        ):
            if before == "?" and after != "?":
                counts["became_accepted"] += 1
                if i < int(b["decisions"]):
                    counts["before_or_at_termination"] += 1
                if 1000 + 200 * i in times:
                    counts["resulting_actions"] += 1
                    key = "correct_time" if after == b["reference"][i] else "wrong_time"
                    counts[key] += 1
    return dict(sorted(counts.items()))


def offset_changes(groups):
    results = {}
    for model in ("filtered", "tuned_bands", "joint_fit"):
        for kind in NORMAL:
            original = groups["variable", kind, "fixed50", model]
            biased = groups["dc", kind, "fixed50", model]
            pairs = list(zip(original, biased, strict=True))
            need(all(x["seed"] == y["seed"] for x, y in pairs), "DC pairing")
            results[model + "_" + kind] = {
                "command_sequences_changed": sum(
                    x["commands"] != y["commands"] for x, y in pairs
                ),
                "action_sequences_changed": sum(
                    x["actions_ms"] != y["actions_ms"] for x, y in pairs
                ),
                "n": len(pairs),
            }
    return results


def build(path, audit_path, secondary=""):
    data = path.read_bytes()
    if path.suffix == ".gz":
        data = gzip.decompress(data)
    rows = list(csv.DictReader(io.StringIO(data.decode("utf8"))))
    with audit_path.open(encoding="utf8") as f:
        audit = {r["subject"]: r for r in csv.DictReader(f)}
    groups = check(rows, audit, secondary)
    # The target describes the first pair. A later, out-of-task cycle can already
    # begin in the final samples of the shorter schedules. Suppress those labels.
    canonical = io.StringIO()
    writer = csv.DictWriter(canonical, rows[0].keys(), lineterminator="\n")
    writer.writeheader()
    for row in rows:
        ref = row["reference"]
        row["reference"] = ref[:24] + "-" * (len(ref) - 24)
        writer.writerow(row)
    data = canonical.getvalue().encode()
    stats = [summary(k, v) for k, v in groups.items()]

    def primary(model):
        return groups["new", "grip", "fixed50", model]

    if secondary:
        comparison = None
    else:
        comparison = compare(primary("r4"), primary("filtered"))
        comparison["primary_filter_threshold_crossings"] = estimate_changes(
            primary("network"), primary("filtered")
        )
        idle = groups["new", "idle", "fixed50", "filtered"]
        comparison["idle_any_action_wilson95_pct"] = wilson(
            sum(bool(r["actions_ms"]) for r in idle), len(idle)
        )
    ops = io.StringIO()
    w = csv.DictWriter(ops, stats[0].keys(), lineterminator="\n")
    w.writeheader()
    w.writerows(stats)
    meta = {
        "source": "synthetic_only",
        "rows": len(rows),
        "inputs": len({(r["cohort"], r["seed"], r["kind"]) for r in rows}),
        "sha256": hashlib.sha256(data).hexdigest(),
        "primary": comparison,
    }
    if secondary == "offsets":
        meta["dc_checks"] = offset_changes(groups)
    prefix = secondary + "-" if secondary else ""
    return {
        prefix + "trials.csv.gz": gzip.compress(data, mtime=0),
        prefix + "summary.csv": ops.getvalue().encode(),
        prefix + "comparison.json": (json.dumps(meta, indent=2) + "\n").encode(),
    }


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("path", type=Path, nargs="?")
    secondary = ap.add_mutually_exclusive_group()
    for name in ("transfer", "factors", "offsets"):
        secondary.add_argument(
            "--" + name, action="store_const", const=name, dest="suite", default=""
        )
    ap.add_argument(
        "--audit", type=Path, default=DEFAULT.parent / "IntentAudit/cases.csv"
    )
    ap.add_argument(
        "--write",
        type=Path,
        help="write to this directory instead of checking committed files",
    )
    args = ap.parse_args()
    prefix = args.suite + "-" if args.suite else ""
    artifacts = build(
        args.path or DEFAULT / (prefix + "trials.csv.gz"),
        args.audit,
        args.suite,
    )
    for name, data in artifacts.items():
        if args.write:
            args.write.mkdir(parents=True, exist_ok=True)
            (args.write / name).write_bytes(data)
        elif not name.endswith(".gz"):
            need((DEFAULT / name).read_bytes() == data, name + " changed")
    print(artifacts[prefix + "comparison.json"].decode())


if __name__ == "__main__":
    main()
