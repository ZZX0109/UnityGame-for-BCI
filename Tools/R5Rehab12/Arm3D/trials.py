"""Controlled rigid-body trials. Use one isolated Bullet world per worker."""
import argparse
from collections import Counter
from importlib.metadata import version
import json
from multiprocessing import get_context
from pathlib import Path

import pybullet as pb

from batch import distribution, write_csv
from dynamics import HZ, simulate
from task import generate, route


def run_one(args):
    seed, mode, sync = args
    if not pb.isConnected():
        pb.connect(pb.DIRECT)
    plan = route(generate(seed))
    return simulate(plan, mode=mode, sync=sync)


def summarize(rows):
    summary = {"pybullet": version("pybullet"), "hz": HZ, "trials": len(rows)}
    normal = [x for x in rows if x["mode"] == "normal"]
    summary["primary"] = dict(n=len(normal),
                              placed=sum(x["event"] == "placed" for x in normal),
                              failureSeeds=[x["seed"] for x in normal if x["event"] != "placed"],
                              shapes={}, routes={})
    for key in ("shape", "route"):
        for value in sorted({x[key] for x in normal}):
            group = [x for x in normal if x[key] == value]
            summary["primary"][key+"s"][value] = dict(n=len(group), events=Counter(x["event"] for x in group))
    summary["primary"]["metrics"] = {}
    for key in ("goalErrorMm", "peakTorqueNm", "peakSpeedRadS", "speedRatio", "peakTrackingMm",
                "armAbsWorkJ", "forcePeakN", "maxVerticalSlipMm", "minFrictionRatio", "neighborDriftMm"):
        data = [x[key] for x in normal if x[key] is not None]
        summary["primary"]["metrics"][key] = dict(n=len(data), values=distribution(data))
    summary["controls"] = {}
    for mode, sync in (("cancel", True), ("cancel", False), ("weak", True),
                       ("wrong", True), ("no_contact", True)):
        group = [x for x in rows if x["mode"] == mode and x["sync"] == sync]
        summary["controls"][mode if sync else "cancelUncoupled"] = dict(
            n=len(group), events=Counter(x["event"] for x in group),
            liftEnabled=sum(x["liftEnabled"] for x in group),
            landedAfterSlip=sum(x["landedAfterSlip"] is True for x in group),
            pauseDriftMm=distribution([x["pauseDriftMm"] for x in group if x["pauseDriftMm"] is not None]),
            minFrictionRatio=distribution(
                [x["minFrictionRatio"] for x in group if x["minFrictionRatio"] is not None]))
    summary["unexpectedSynced"] = [
        [x["seed"], x["mode"], x["event"]] for x in rows if x["sync"] and not x["expected"]]
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--count", type=int, default=256)
    parser.add_argument("--paired", type=int, default=32)
    parser.add_argument("--start", type=int, default=10000)
    parser.add_argument("--workers", type=int, choices=(1, 2), default=1)
    args = parser.parse_args()
    if not 1 <= args.paired <= args.count or args.start < 0:
        parser.error("require count >= paired >= 1 and start >= 0")
    args.output.mkdir(parents=True, exist_ok=True)
    jobs = [(seed, "normal", True) for seed in range(args.start, args.start+args.count)]
    for seed in range(args.start, args.start+args.paired):
        jobs += [(seed, m, True) for m in ("cancel", "weak", "no_contact", "wrong")]
        jobs.append((seed, "cancel", False))
    rows = []
    with get_context("spawn").Pool(args.workers) as pool:
        for row in pool.imap(run_one, jobs, chunksize=1):
            rows.append(row)
            if len(rows) % 32 == 0:
                print(f"{len(rows)}/{len(jobs)} physics trials", flush=True)
    write_csv(args.output/"trials.csv", rows)
    summary = summarize(rows)
    report = json.dumps(summary, indent=2, sort_keys=True, allow_nan=False)
    (args.output/"dynamics.json").write_text(report+"\n", encoding="utf-8")
    print(report)
    if any(x["mode"] in ("wrong", "no_contact") and x["liftEnabled"] for x in rows):
        raise SystemExit("unconfirmed lift")


if __name__ == "__main__":
    main()
