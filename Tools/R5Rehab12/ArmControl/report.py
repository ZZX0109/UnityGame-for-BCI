"""Summarize fully matched Arm3D runs; keep stopped and incomplete cases."""
import argparse
from collections import Counter
import csv
import json
from math import comb, isfinite
from pathlib import Path

import numpy as np

from compare import FAULTS, jobs, scene, task_signature
from policy import adapt
from task import route


def load(paths, strategy):
    data = {}
    for path in paths:
        with path.open(encoding="utf-8", newline="") as src:
            for row in csv.DictReader(src):
                key = (row["cohort"], int(row["seed"]), row["mode"])
                if key in data or row["strategy"] != strategy or row["sync"] != "True":
                    raise ValueError(f"duplicate or mismatched row {key}")
                if row["signature"] != task_signature(scene(*key[:2])):
                    raise ValueError(f"modified task {key}")
                if row["event"] == "placed" and (row["stable"] != "True"
                        or row["liftEnabled"] != "True" or row["collisions"]):
                    raise ValueError(f"inconsistent completion {key}")
                data[key] = row
    return data


def changes(pairs):
    success = [(a["event"] == "placed", b["event"] == "placed") for a, b in pairs]
    rescued = sum(not a and b for a, b in success)
    regressed = sum(a and not b for a, b in success)
    n = rescued+regressed
    conditional = (min(1., 2*sum(comb(n, k) for k in range(min(rescued, regressed)+1))/2**n)
                   if n else None)
    return dict(n=len(pairs), baseline=sum(a for a, _ in success),
                controlled=sum(b for _, b in success), recovered=rescued,
                regressed=regressed, neither=sum(not a and not b for a, b in success),
                both=sum(a and b for a, b in success),
                exactPairedP=round(conditional, 7) if conditional is not None else None)


def paired_metric(pairs, metric):
    values = [(float(a[metric]), float(b[metric])) for a, b in pairs if a[metric] and b[metric]]
    if not values:
        return {"n": 0}
    if not all(isfinite(v) for point in values for v in point):
        raise ValueError("nonfinite metric "+metric)
    left, right = np.array(values).T
    return dict(n=len(values), baselineMedian=round(float(np.median(left)), 6),
                controlledMedian=round(float(np.median(right)), 6),
                medianDifference=round(float(np.median(right-left)), 6),
                baselineP95=round(float(np.percentile(left, 95)), 6),
                controlledP95=round(float(np.percentile(right, 95)), 6))


def outcome(rows):
    return dict(events=Counter(x["event"] for x in rows), collisionTrials=sum(bool(x["collisions"]) for x in rows),
                liftEnabled=sum(x["liftEnabled"] == "True" for x in rows),
                landedAfterSlip=sum(x["landedAfterSlip"] == "True" for x in rows),
                failures=[int(x["seed"]) for x in rows if x["expected"] != "True"])


def normal(pairs):
    completed = [(a,b) for a,b in pairs if a["event"] == b["event"] == "placed"]
    revised = [(a,b) for a,b in pairs if b["change"].startswith("pivot_wait")]
    changed = [(a,b) for a,b in completed if b["change"].startswith("pivot_wait")]
    return dict(success=changes(pairs), baseline=outcome([a for a,b in pairs]),
                controlled=outcome([b for a,b in pairs]),
                intervention=Counter(b["change"] for a,b in pairs),
                revised=changes(revised), revisedPlanS=paired_metric(revised, "plannedS"),
                byShape={s: changes([(a,b) for a,b in pairs if a["shape"] == s])
                         for s in ("box", "cylinder")},
                byRoute={s: changes([(a,b) for a,b in pairs if a["route"] == s])
                         for s in sorted({a["route"] for a,b in pairs})},
                plannedS=paired_metric(pairs, "plannedS"),
                completed={metric: paired_metric(completed, metric) for metric in
                           ("goalErrorMm", "armAbsWorkJ", "finalYawErrorDeg", "peakTrackingMm")},
                revisedCompleted={metric: paired_metric(changed, metric) for metric in
                                  ("peakYawRadS", "maxPadDifferenceN", "goalErrorMm", "armAbsWorkJ",
                                   "peakTrackingMm", "finalYawErrorDeg", "minCos", "maxVerticalSlipMm")})


def summarize(base, controlled, require_full=True):
    if base.keys() != controlled.keys() or not base:
        raise ValueError("unpaired rows")
    expected = set(jobs()) | {("stress", i, "normal") for i in range(70000, 70064)}
    if require_full and set(base) != expected:
        raise ValueError(f"incorrect cohorts: {len(expected-base.keys())} missing, {len(base.keys()-expected)} extra")
    for key, a in base.items():
        b = controlled[key]
        for field in ("signature", "massG", "widthMm", "friction", "shape", "route", "turnDeg"):
            if a[field] != b[field]:
                raise ValueError(f"pair changed {key} {field}")
        if float(b["addedS"]) < -1e-6:
            raise ValueError("negative added time")
    result = {"pairs": len(base), "runs": 2*len(base)}
    for cohort in ("prior", "new", "stress"):
        pairs = [(base[k], controlled[k]) for k in base if k[0] == cohort]
        if pairs:
            result[cohort] = normal(pairs)
    result["controls"] = {}
    for mode in FAULTS:
        pairs = [(base[k], controlled[k]) for k in base if k[2] == mode]
        result["controls"][mode] = dict(n=len(pairs), baseline=outcome([a for a,b in pairs]),
                                        controlled=outcome([b for a,b in pairs]))
    return result


def planned_stage(row):
    # Arm3D labels both the translation and in-place turn "transfer". Rebuild
    # the timing to distinguish them without changing the archived simulator.
    if row["event"] != "slip" or row["mode"] != "normal":
        return row["stopPhase"]
    plan = route(scene(row["cohort"], int(row["seed"])))
    if row["strategy"] == "controlled":
        plan, action = adapt(plan)
        if action != row["change"]:
            raise ValueError("trajectory mismatch")
    seconds = float(row["lostMs"])/1000.
    motion = next(m for m in plan.moves if seconds <= m.start_time+m.duration+1e-8)
    if motion.phase != row["stopPhase"]:
        raise ValueError("unmatched event timestamp")
    if motion.phase == "transfer" and np.allclose(motion.start[:5], motion.end[:5], atol=1e-9):
        return "stationary_pivot"
    return motion.phase


def forensic_rows(base, controlled):
    cases = []
    for key, left in base.items():
        right = controlled[key]
        if left["expected"] == right["expected"] == "True" and key[2] == "normal":
            continue
        for record in (left, right):
            fields = ("cohort", "seed", "strategy", "mode", "change", "event", "stopPhase",
                      "lostMs", "landedAfterSlip", "minCos", "minRawN", "minGatedN",
                      "maxVerticalSlipMm", "goalErrorMm", "plannedS")
            case = {field: record[field] for field in fields}
            case["plannedStage"] = planned_stage(record)
            cases.append(case)
    return cases


def prior_replay(rows):
    reference = Path(__file__).resolve().parents[3]/"Docs"/"R5Rehab12"/"Arm3D"/"trials.csv"
    with reference.open(encoding="utf-8", newline="") as src:
        prior = {int(r["seed"]):r for r in csv.DictReader(src)
                 if r["mode"] == "normal" and r["event"] == "slip"}
    changed = {}
    for key, replay in rows.items():
        if key[0] != "prior":
            continue
        differences = [name for name, value in prior[key[1]].items() if replay[name] != value]
        if differences:
            changed[str(key[1])] = differences
    return dict(archived=len(prior), fieldsChanged=changed)


def run(folder):
    raw = [load([folder/f"{s}.csv", folder/f"stress-{s}.csv"], s)
           for s in ("baseline", "controlled")]
    summary = summarize(*raw)
    summary["priorReplay"] = prior_replay(raw[0])
    (folder/"summary.json").write_text(json.dumps(summary, indent=2, sort_keys=True,
                                                 allow_nan=False)+"\n", encoding="utf-8")
    cases = forensic_rows(*raw)
    with (folder/"stops.csv").open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, cases[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(cases)
    for cohort in ("prior", "new", "stress"):
        print(cohort, summary[cohort]["success"])
    for name, group in summary["controls"].items():
        print(name, group["n"], group["controlled"])
    if any(d[side]["liftEnabled"] for name, d in summary["controls"].items()
           for side in ("baseline", "controlled") if name in ("wrong", "no_contact")):
        raise SystemExit("unsafe lift")
    if any(row["collisions"] for version in raw for row in version.values()):
        raise SystemExit("collision")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("folder", type=Path)
    run(cli.parse_args().folder)
