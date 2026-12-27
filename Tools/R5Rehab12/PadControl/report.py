"""Audit denominators, matched identities, motion limits and outcomes before summarising."""

import argparse
import csv
import json
from collections import Counter, defaultdict
from pathlib import Path

import numpy as np

from experiment import ARCHIVE, ARMS, CONTROLS, PRIMARY, TEST, base, plan, protocol

DOC = Path(__file__).resolve().parents[3] / "Docs/R5Rehab12/PadControl"
LOW = ("original", "landing", "fixed")
OPEN = ("original", "high_open")
DROP = ("no_thumb", "blind_thumb", "cut_thumb", "blind_support")


def check(valid, *context):
    if not valid:
        raise ValueError(context)


def csv_rows(path):
    with path.open(newline="", encoding="utf-8") as handle:
        return list(csv.DictReader(handle))


def audit(folder):
    frozen = json.loads((folder / "protocol.json").read_text())
    check(frozen == json.loads(json.dumps(protocol())), "different protocol, source or PyBullet version")
    previous = csv_rows(ARCHIVE)
    replay = csv_rows(folder / "archive.csv")
    unique = {}
    check(len(replay) == len(previous) == 1920, "archive size")
    for before, after in zip(previous, replay, strict=True):
        for field, value in before.items():
            if not field.startswith("retry"):
                check(after[field] == value, "prior trial not reproduced", field, after)
        key = int(after["seed"]), after["mode"], after["condition"]
        check(key not in unique, "duplicate archive ID", key)
        unique[key] = after
        after["accepted"] = int(after["outcome"] == "placed")
        after["stop"] = ""
    rows = csv_rows(folder / "trials.csv")
    check(len(rows) == frozen["attempts"], "attempt count", len(rows))
    objects = {}
    original = {}
    normal = {}
    # Landing-only and post-hold fault injection cannot change an earlier hold score.
    hold_keys = ("lift_frames", "opposed_frames", "stable_frames", "max_lag_mm", "contact_pads")
    for row, expected in zip(rows, plan(), strict=True):
        split, seed, mode, condition, arm = expected
        got = row["split"], int(row["seed"]), row["mode"], row["condition"], row["arm"]
        check(got == expected, "missing or reordered trial", got, expected)
        accepted = row["outcome"] == "placed" and not row["stop"]
        check(int(row["accepted"]) == int(accepted), "accepted after abort or failed placement", got)
        check((int(row["stop_tick"]) >= 0) == bool(row["stop"]), "missing stop tick", got)
        good = int(row["stable_frames"])
        on_table = int(row["supported_frames"])
        clear = int(row["release_frames"])
        check(
            0 <= good <= min(int(row["lift_frames"]), int(row["opposed_frames"])) <= 32
            and 0 <= on_table <= 7
            and 0 <= clear <= 10,
            "outside score windows",
            got,
        )
        peak = float(row["peak_mm"])
        # A recorded 50.000 mm can lie on either side of 50 before rounding.
        if row["outcome"] == "no_lift":
            check(peak <= 50 and good == 0, "bad no-lift label", got)
        else:
            label = (
                "unstable"
                if good < 30
                else "unsupported"
                if not on_table
                else "release"
                if clear < 8
                else "placed"
            )
            check(peak >= 50 and row["outcome"] == label, "score mismatch", got)
        holds = tuple(row[k] for k in hold_keys)
        if arm == "original":
            original[seed, mode, condition] = holds
        elif arm == "landing":
            check(holds == original[seed, mode, condition], "landing arm changed an earlier score", got)
        if arm == "adaptive" and condition == "normal":
            normal[seed, mode] = holds
        if condition == "blind_support":
            check(holds == normal[seed, mode], "late fault changed an earlier score", got)
        identity = tuple(row[key] for key in ("width_mm", "shape", "mass_g"))
        check(objects.setdefault(seed, identity) == identity, "different object", got)
        check(0.0 < float(row["max_load"]) <= (4.8 if arm in LOW else 9.6), "drive limit", got)
        check(0.0 <= float(row["max_lift_cmd_mm"]) <= 64.0, "stage limit", got)
        if condition in ("slick", "reduced"):
            check(float(row["mu"]) == (0.04 if condition == "slick" else 0.18), "friction", got)
        else:
            check(objects.setdefault(("mu", seed), row["mu"]) == row["mu"], "different friction", got)
        if split == "development":
            prior = unique[seed, mode, condition]
            check(all(prior[k] == row[k] for k in ("width_mm", "mass_g", "shape", "mu")), "dev mismatch", got)
        if arm not in OPEN and int(row["release_tick"]) >= 0:
            check(int(row["prior_support"]) >= 3, "early opening", got)
        if condition in DROP:
            check(row["stop"] and not accepted, "fault still accepted", got)
        if condition in ("no_thumb", "blind_thumb"):
            check(float(row["max_lift_cmd_mm"]) == 0.0, "lift without thumb confirmation", got)
        if condition == "no_thumb":
            check(int(row["first_opposition"]) == -1, "absent thumb sensed", got)
        if condition == "cut_thumb":
            check(int(row["stop_tick"]) <= 127, "slow interlock", got)
        if condition == "blind_support":
            check(int(row["release_tick"]) < 150, "release during support blackout", got)
    return replay, rows


def select(rows, **args):
    return [row for row in rows if all(row[key] == value for key, value in args.items())]


def accepted(rows):
    return sum(int(r["accepted"]) for r in rows)


def describe(rows):
    wins = accepted(rows)
    stats = {
        "n": len(rows),
        "accepted": wins,
        "accepted_percent": round(100 * wins / len(rows), 3),
        "outcomes": dict(Counter(r["outcome"] for r in rows)),
        "stops": dict(Counter(r["stop"] for r in rows if r["stop"])),
        "placed_but_stopped": sum(r["outcome"] == "placed" and bool(r["stop"]) for r in rows),
        "accepted_by_mode": {mode: accepted(select(rows, mode=mode)) for mode in base.GRASPS},
        "accepted_by_shape": {shape: accepted(select(rows, shape=shape)) for shape in ("box", "cylinder")},
        "mean_drive_limit": round(sum(float(r["mean_limit"]) for r in rows) / len(rows), 3),
        "reached_9p6": sum(float(r["max_load"]) >= 9.6 for r in rows),
    }
    if "first_opposition" in rows[0]:
        stats.update(
            bilateral_seen=sum(int(r["first_opposition"]) >= 0 for r in rows),
            commanded_up=sum(float(r["max_lift_cmd_mm"]) > 0 for r in rows),
            opening_commanded=sum(int(r["release_tick"]) >= 0 for r in rows),
            boosted=sum(int(r["boosts"]) > 0 for r in rows),
            peak_simulated_reaction=max(float(r["peak_reaction"]) for r in rows),
            largest_radius_mm=max(float(r["max_radius_mm"]) for r in rows),
            p95_post_217_mm=round(float(np.percentile([float(r["post_217_mm"]) for r in rows], 95)), 3),
        )
    return stats


def paired(before, after, bootstrap=None):
    # The sampling unit is an object, not a pad, frame or grasp mode.
    by_id = {(r["seed"], r["mode"]): r for r in before}
    changes = defaultdict(list)
    recovered = regressed = kept = release_fixed = 0
    for now in after:
        old = by_id.pop((now["seed"], now["mode"]))
        a, b = int(old["accepted"]), int(now["accepted"])
        recovered += int(b > a)
        regressed += int(b < a)
        kept += int(a == b == 1)
        release_fixed += int(old["outcome"] == "release" and b)
        changes[int(now["seed"])].append(b - a)
    check(not by_id, "incomplete pairing")
    check(all(len(v) == len(base.GRASPS) for v in changes.values()), "missing grasp")
    delta = np.array([sum(changes[key]) / len(base.GRASPS) for key in sorted(changes)])
    result = {
        "n": len(after),
        "both": kept,
        "gain": recovered,
        "loss": regressed,
        "neither": len(after) - kept - recovered - regressed,
        "old_release_accepted": release_fixed,
        "delta_pp": round(float(100 * delta.mean()), 3),
    }
    if bootstrap is not None:
        samples = delta[bootstrap].mean(axis=1)
        result["cluster_95_pp"] = np.round(np.percentile(100 * samples, [2.5, 97.5]), 3).tolist()
    return result


def summarize(folder):
    old, new = audit(folder)
    indices = np.random.default_rng(5211).integers(len(TEST), size=(5000, len(TEST)))
    report = {
        "total": len(old) + len(new),
        "replayed": len(old),
        "new": len(new),
        "development": {},
        "held_out": {},
        "controls": {},
    }
    for cond in PRIMARY:
        before = select(old, condition=cond)
        releases = select(before, outcome="release")
        after = select(new, split="development", condition=cond)
        report["development"][cond] = {
            "original": describe(before),
            "adaptive": describe(after),
            "release_failed_frames_gt_2": {
                key: sum(int(r[key]) > 2 for r in releases)
                for key in ("residual_frames", "detached_frames", "off_height_frames")
            },
            "changes": paired(before, after),
        }
        test = select(new, split="held_out", condition=cond)
        arms = {arm: select(test, arm=arm) for arm in ARMS}
        changes = {
            arm: paired(arm_rows, arms["adaptive"], indices)
            for arm, arm_rows in arms.items()
            if arm != "adaptive"
        }
        heavy = [r for r in arms["adaptive"] if float(r["mass_g"]) > 180]
        light = [r for r in arms["adaptive"] if float(r["mass_g"]) <= 180]
        report["held_out"][cond] = {
            "arms": {arm: describe(arm_rows) for arm, arm_rows in arms.items()},
            "adaptive_vs": changes,
            "landing_vs_original": paired(arms["original"], arms["landing"], indices),
            "adaptive_mass_g": {
                "gt_180": [accepted(heavy), len(heavy)],
                "lte_180": [accepted(light), len(light)],
            },
        }
    for cond in CONTROLS:
        report["controls"][cond] = describe(select(new, split="control", condition=cond))
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, default=DOC, nargs="?")
    parser.add_argument("--check", action="store_true", help="Verify stored results without writing")
    args = parser.parse_args()
    output = args.folder / "results.json"
    summary = summarize(args.folder)
    if args.check:
        check(summary == json.loads(output.read_text()), "summary mismatch")
    else:
        output.write_text(json.dumps(summary, indent=2, sort_keys=True) + "\n")
    print("Validated", summary["total"], "attempts")
