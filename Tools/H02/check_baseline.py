"""Read LL01 baseline evidence. Does not launch Unity or alter captured data."""
import argparse
import csv
import json
import math
from collections import defaultdict
from pathlib import Path


def rows(path):
    with path.open(newline="", encoding="utf-8-sig") as src:
        return list(csv.DictReader(src))


def expect(condition, reason):
    if not condition:
        raise ValueError(reason)


def study(file):
    original = Path(__file__).resolve().parents[2] / "ArtSource/UnifiedHuman/Evidence/motion.csv"
    prior = rows(original)
    current = rows(file)
    expect(len(prior) == len(current) == 32, "Expected both 16-trial suites")
    changed = []
    for old, new in zip(prior, current):
        key = old["body"] + "/" + old["trial"]
        for column, value in old.items():
            if value != new[column]:
                changed.append([key, column, value, new[column]])
        expect([old[k] for k in ("body", "trial", "frames")] ==
               [new[k] for k in ("body", "trial", "frames")], key)
        if new["trial"] == "limit":
            expect(new["limited"] == "True" and new["limitMaskL"] == "8"
                   and float(new["kneeRequestedL_deg"]) == 200
                   and float(new["kneeAppliedL_deg"]) == 130, key)
        if new["trial"] in {"walk", "ik", "calibrated"}:
            expect(new["solver"] == "IK" and not new["kneeRequestedL_deg"]
                   and not new["kneeAppliedL_deg"] and not new["limitMaskL"], key)
    return changed


def evaluate(folder):
    groups = defaultdict(list)
    for row in rows(folder / "baseline-feet.csv"):
        groups[row["body"], row["trial"], row["driven"]].append(row)
    summary = rows(folder / "baseline-summary.csv")
    expect(len(groups) == len(summary) == 46, "Incomplete motion set")
    expect({k[0] for k in groups} == {"Atlas", "Iris"}, "Expected baseline prefabs")
    for name in ("Atlas", "Iris"):
        trials = {k[1] for k in groups if k[0] == name}
        expect(len(trials) == 14, f"{name} should have 14 distinct trials")
    total = locked = 0
    worst = defaultdict(float)
    expected = [(i, side) for i in range(61) for side in (0, 1)]
    for record in summary:
        key = tuple(record[c] for c in ("body", "trial", "driven"))
        sample = groups.pop(key)
        expect([(int(r["frame"]), int(r["foot"])) for r in sample] == expected,
               f"{key} samples missing or duplicated")
        support = [r for r in sample if r["locked"] == "True"]
        expect(len(support) == int(record["lockedFootSamples"]) >= 61,
               f"{key} support count mismatch")
        expect(all(r["locked"] in ("True", "False") for r in sample),
               f"{key} invalid support flag")
        for row in sample:
            expect(all(math.isfinite(float(row[c])) for c in ("bakedFloor_mm", "probeFloor_mm")),
                   f"{key} invalid measure")
        total += len(sample)
        locked += len(support)
        raw = {
            "minAllFeet_mm": min(float(r["bakedFloor_mm"]) for r in sample),
            "minLocked_mm": min(float(r["bakedFloor_mm"]) for r in support),
            "maxLockedGap_mm": max(0, max(float(r["bakedFloor_mm"]) for r in support)),
            "maxSlipXZ_mm": max(float(r["lockedSlipXZ_mm"]) for r in support),
            "maxProbeMismatch_mm": max(abs(float(r["bakedFloor_mm"]) - float(r["probeFloor_mm"]))
                                      for r in sample),
            "maxIKError_mm": max(float(r["ikError_mm"] or 0) for r in sample)
        }
        for column, value in raw.items():
            # Each raw and summary field is independently rounded to 5 decimals.
            expect(abs(float(record[column]) - value) <= 0.00011,
                   f"{key} {column} inconsistent")
            if column.startswith("max"):
                worst[column] = max(worst[column], float(record[column]))
        worst["penetration_mm"] = max(worst["penetration_mm"], -raw["minLocked_mm"])
    expect(not groups, "Unpaired summary")
    expect(worst["penetration_mm"] <= 2 and worst["maxSlipXZ_mm"] <= 5,
           "Support bounds exceeded")
    return dict(assets=["Atlas", "Iris"], studyRows=32,
                originalColumnsChanged=study(folder / "motion.csv"),
                motionGroups=len(summary), frames=total // 2, footSamples=total,
                lockedFootSamples=locked, maxima=worst)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, help="PlayMode -llH02Evidence directory")
    print(json.dumps(evaluate(parser.parse_args().folder), ensure_ascii=False, indent=2))
