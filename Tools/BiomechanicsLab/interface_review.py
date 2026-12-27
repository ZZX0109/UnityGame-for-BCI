"""D07. Compare measurements from isolated simulations. No transport or device API."""

from math import ceil

from elbow import number


def template():
    return dict(
        schema="sim-interface/1",
        scope="offline",
        requested=[],
        max_extra_hours=4.0,
        baseline=None,
        ros2=None,
        isaac=None,
    )


def summarize(row):
    if row is None:
        return None
    if row.get("scope") != "offline" or not isinstance(row["replay"], str) or not row["replay"]:
        raise ValueError("need isolated simulation replay ID")
    hours = row.get("deployment_h")
    timings = row.get("latency_ms")
    recovery = row.get("fault_recovery_ms")
    features = row.get("demonstrated")
    if (
        hours is None
        or not isinstance(timings, list)
        or len(timings) < 20
        or not isinstance(recovery, dict)
        or not recovery
        or not isinstance(features, list)
    ):
        return None
    if not set(features).issubset({"multi_node", "sensor_simulation"}):
        raise ValueError("unknown capability")
    if any(x is None for x in [*timings, *recovery.values()]):
        return None
    if any(number(x, "simulation measurement") < 0 for x in [hours, *timings, *recovery.values()]):
        raise ValueError("negative cost, latency or recovery")
    return dict(
        replay=row["replay"],
        deployment_h=hours,
        frames=len(timings),
        latency_p95_ms=sorted(timings)[ceil(0.95 * len(timings)) - 1],
        faults=sorted(recovery),
        worst_recovery_ms=max(recovery.values()),
        demonstrated=sorted(set(features)),
    )


def decide(plan):
    if plan["schema"] != "sim-interface/1" or plan["scope"] != "offline":
        raise ValueError("simulation-only assessment")
    required = set(plan["requested"])
    if not required.issubset({"multi_node", "sensor_simulation"}):
        raise ValueError("unknown request")
    budget = number(plan["max_extra_hours"], "max_extra_hours")
    if budget < 0:
        raise ValueError("negative installation budget")
    baseline = summarize(plan.get("baseline"))
    report = dict(
        baseline=baseline, candidates={}, recommendation="keep_current", control_enabled=False
    )
    for name in ("ros2", "isaac"):
        candidate = summarize(plan.get(name))
        row = dict(summary=candidate, extra_h=None, demonstrated_gain=None)
        report["candidates"][name] = row
        if not required:
            row["reason"] = "not_requested"
        elif not baseline or not candidate:
            row["reason"] = "missing_measurements"
        elif any(baseline[k] != candidate[k] for k in ("replay", "frames", "faults")):
            row["reason"] = "unpaired"
        else:
            gained = required.intersection(candidate["demonstrated"]) - set(baseline["demonstrated"])
            row.update(
                extra_h=candidate["deployment_h"] - baseline["deployment_h"],
                demonstrated_gain=sorted(gained),
            )
            if not gained or not required.issubset(candidate["demonstrated"]):
                row["reason"] = "no_complete_gain"
            elif (
                row["extra_h"] > budget
                or candidate["latency_p95_ms"] > baseline["latency_p95_ms"]
                or candidate["worst_recovery_ms"] > baseline["worst_recovery_ms"]
            ):
                row["reason"] = "cost_or_regression"
            else:
                row["reason"] = "review_offline_only"
                report["recommendation"] = "review_simulator"
    return report
