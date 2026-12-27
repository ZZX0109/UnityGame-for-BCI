"""Timing-only ablation and read-only physical traces for development cases."""
import argparse
from dataclasses import replace
from pathlib import Path

from compare import Monitor, OLD_STOPS, trial
from policy import WAIT_STEPS, safe_time

from batch import write_csv
from dynamics import simulate
from task import generate, route


def timing_only(plan):
    """Retain Arm3D headings, impose the same quintic duration bounds as controlled."""
    i = next(i for i,m in enumerate(plan.moves) if m.phase == "outbound")+1
    for wait in WAIT_STEPS if plan.trigger is not None else (0.,):
        option = replace(plan, moves=plan.moves[:i])
        if wait and not option.append("detour", option.current, True, wait):
            continue
        for m in plan.moves[i:]:
            seconds = safe_time(m.start, m.end, m.duration) if m.carry else m.duration
            if not option.append(m.phase, m.end, m.carry, seconds):
                break
        else:
            return option
    return plan


def replay(output):
    summary, signals = [], []
    for seed in OLD_STOPS:
        for strategy in ("baseline", "timing_only", "controlled"):
            if strategy == "timing_only":
                plan = timing_only(route(generate(seed)))
                monitor = Monitor(plan, save=True)
                result = dict(**simulate(plan, observe=monitor), **monitor.summary(), plannedS=plan.total_time)
                trace = monitor.trace
            else:
                result, trace = trial(("prior", seed, "normal"), strategy, save=True)
            fields = ("event", "stopPhase", "lostMs", "landedAfterSlip", "minCos", "plannedS",
                      "peakYawRadS", "minGatedN", "minRawN", "maxPadDifferenceN", "goalErrorMm",
                      "finalYawErrorDeg")
            summary.append(dict(seed=seed, strategy=strategy, **{k:result[k] for k in fields}))
            signals.extend(dict(seed=seed, strategy=strategy, **item) for item in trace)
            print(seed, strategy, result["event"], result["minCos"], flush=True)
    output.mkdir(parents=True, exist_ok=True)
    write_csv(output/"ablation.csv", summary)
    write_csv(output/"traces.csv", signals)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    replay(parser.parse_args().output)
