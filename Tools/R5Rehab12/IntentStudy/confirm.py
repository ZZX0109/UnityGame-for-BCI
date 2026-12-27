"""Optional offline sensitivity analysis. Delay only CLOSE, and require REST to release.
No scores, recorded channels, weights or target intervals are consulted by replay().
"""

import argparse
import csv
import gzip
import io
import statistics
from collections import defaultdict
from dataclasses import dataclass

from report import DEFAULT, need


@dataclass(frozen=True)
class Trace:
    actions: tuple
    releases: int
    placed: bool
    end: int
    reason: str


def replay(commands, reachable, required):
    need(
        1 <= required <= 6
        and len(commands) in (26, 27)
        and set(commands) <= set("COR?!"),
        "commands",
    )
    run = 0
    actions = []
    releases = 0
    neutral = False
    for index, cmd in enumerate(commands[:26]):
        t = 1000 + 200 * index
        closed = bool(len(actions) % 2)
        holding = closed and reachable
        if cmd == "!" or (holding and cmd == "?"):
            return Trace(
                tuple(actions),
                releases,
                False,
                index + 1,
                "stop" if cmd == "!" else "reject",
            )
        if t < 1300 or t >= 5800:
            continue
        if not closed:
            run = run + 1 if cmd == "C" else 0
            if run >= required:
                actions.append(t)
                neutral = False
                run = 0
        elif cmd == "R":
            neutral = True
        elif cmd == "O":
            if holding and not neutral:
                return Trace(tuple(actions), releases, False, index + 1, "blocked")
            actions.append(t)
            releases += int(holding)
    return Trace(
        tuple(actions), releases, bool(releases and len(actions) % 2 == 0), 26, "end"
    )


def strict(trace, row):
    if not trace.placed or len(trace.actions) != 2 or row["kind"] != "grip":
        return False
    c, o = trace.actions
    return int(row["close_start"]) < c <= int(row["close_end"]) and int(
        row["open_start"]
    ) < o <= int(row["open_end"])


def evaluate():
    with (DEFAULT / "neutral.csv").open(encoding="utf8") as f:
        reference = {
            tuple(r[k] for k in ("suite", "cohort", "kind", "model", "arm")): r
            for r in csv.DictReader(f)
        }
    bins = defaultdict(list)
    for suite in ("main", "transfer", "factors", "offsets"):
        source = DEFAULT / (("" if suite == "main" else suite + "-") + "trials.csv.gz")
        with gzip.open(source, "rt", encoding="utf8") as f:
            for r in csv.DictReader(f):
                key = (suite, r["cohort"], r["kind"], r["model"], r["arm"])
                reach = abs(int(r["offset_mm"])) <= (10 if r["arm"] == "off" else 20)
                baseline = replay(r["commands"], reach, 1)
                before = strict(baseline, r)
                for count in (1, 2, 3, 4, 6):
                    t = replay(r["commands"], reach, count) if count != 1 else baseline
                    ok = strict(t, r)
                    lag = t.actions[0] - baseline.actions[0] if ok and before else None
                    bins[key + (count,)].append(
                        (
                            bool(t.actions),
                            t.placed,
                            ok,
                            t.releases,
                            t.reason == "blocked",
                            t.reason == "reject",
                            t.end > int(r["decisions"]),
                            ok and not before,
                            before and not ok,
                            lag,
                        )
                    )
    fields = (
        "any_close",
        "placed",
        "strict",
        "releases",
        "blocked",
        "held_reject",
        "longer_prefix",
        "gained",
        "lost",
    )
    text = io.StringIO()
    writer = csv.writer(text, lineterminator="\n")
    writer.writerow(
        (
            "suite",
            "cohort",
            "kind",
            "model",
            "arm",
            "required",
            "n",
            *fields,
            "common_success",
            "close_delay_ms",
        )
    )
    need(len(bins) == len(reference) * 5, "incomplete")
    for key, rows in bins.items():
        values = [sum(v) for v in list(zip(*rows))[:-1]]
        if key[-1] == 1:
            ref = reference[key[:-1]]
            need(
                len(rows) == int(ref["n"])
                and all(int(ref[k]) == v for k, v in zip(fields[:6], values)),
                ("C# disagreement", key),
            )
        lag = [r[-1] for r in rows if r[-1] is not None]
        writer.writerow(
            (*key, len(rows), *values, len(lag), statistics.median(lag) if lag else "")
        )
    return text.getvalue()


def tests():
    def check(cmd, required=3):
        return replay(("RR" + cmd).ljust(26, "R"), True, required)

    need(not check("CC?CCO").actions, "rejection reset")
    need(not check("CCOCCO").actions, "open reset")
    need(check("CCCR!O").reason == "stop", "stop")
    need(check("CCCR?O").reason == "reject", "reject")
    need(check("CCCO").reason == "blocked", "absent neutral")
    need(check("CCCRO").actions == (1800, 2200), "causality")
    need(check("CCCROCCCO").reason == "blocked", "reset after release")
    need(not check("R" * 20 + "CCC").actions, "overrun")
    need(not replay("RRCCCRO".ljust(26, "R"), False, 3).placed, "geometry")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--write", action="store_true")
    args = ap.parse_args()
    tests()
    results = evaluate()
    out = DEFAULT / "confirm.csv"
    if args.write:
        out.write_text(results, encoding="utf8")
    else:
        need(out.read_text(encoding="utf8") == results, "sensitivity output")
    print("Neutral C# reference reproduced, nine transition tests passed.")
