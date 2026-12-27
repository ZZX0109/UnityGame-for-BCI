"""B16 through B22. Compare frozen operating points on the same synthetic trials."""

from collections import defaultdict
from datetime import date
from math import ceil
from statistics import mean

import numpy as np

from elbow import number
from sync_trials import STEP_S, index, synchronize

METHODS = ("gaze_motion", "plus_emg", "plus_eeg", "eeg_only")
ACTION = {"look": 0, "close": 1, "open": -1, "switch": 0, "cancel": 0, "rest": 0}
BUDGET_PER_MIN = 1.0
GRID = (0.25, 0.35, 0.45, 0.55, 0.65, 0.75, 0.85, 0.95)
STAGES = ("bare", "worn", "assisted", "withdrawn")


def p95(data):
    return sorted(data)[ceil(0.95 * len(data)) - 1] if data else None


def ci(samples):
    """Paired bootstrap of independent units; repeatable descriptive intervals."""
    if len(samples) < 2:
        return None
    rng = np.random.default_rng(7301)
    indices = rng.integers(len(samples), size=(1000, len(samples)))
    values = np.asarray(samples)[indices].mean(axis=1)
    return np.percentile(values, [2.5, 97.5]).tolist()


def signals(row):
    # All methods use the same paired windows, including the baseline comparator.
    gaze, motion, emg, eeg = row
    return (gaze * motion, gaze * (motion + emg) / 2, gaze * (motion + emg + eeg) / 3, eeg)


def activations(trace, threshold):
    """Two consecutive confirmations. Re-arm after returning below half threshold."""
    events, armed, prior = [], True, 0
    for i, level in enumerate(trace):
        sign = 1 if level >= threshold else -1 if level <= -threshold else 0
        if abs(level) < threshold * 0.5:
            armed = True
        if sign and sign == prior and armed:
            events.append((sign, (i + 1) * STEP_S))
            armed = False
        prior = sign
    return events


def prepare(session, rows):
    seen, end, out = set(), 0, []
    for item in session["trials"]:
        key, cue = item["id"], item["cue"]
        start = index(item["start"], "start")
        stop = index(item["stop"], "stop")
        if not isinstance(key, str) or not key or key in seen or cue not in ACTION:
            raise ValueError("unknown or duplicate trial")
        if (
            start != end
            or stop > len(rows)
            or (stop - start < 600 if cue == "rest" else stop - start != 10)
        ):
            raise ValueError("need contiguous 1s cues and continuous rest >=60s")
        seen.add(key)
        end = stop
        sample = rows[start:stop]
        columns = None
        if all(None not in r for r in sample):
            columns = tuple(zip(*(signals(r) for r in sample)))
        out.append((key, cue, columns))
    if end != len(rows) or {r[1] for r in out} != set(ACTION):
        raise ValueError("unlabelled windows or missing cue type")
    return out


def score(trials, method, threshold):
    count = {"open": 0, "close": 0}
    successes, reverse, abstain = [], [], []
    invalid, false, seconds, distracted, controls, latencies = [], 0, 0.0, 0, 0, []
    for key, cue, columns in trials:
        if columns is None:
            invalid.append(key)
            continue
        y = ACTION[cue]
        trace = columns[method]
        events = activations(trace, threshold)
        if cue == "rest":
            seconds += len(trace) * STEP_S
            false += len(events)
        elif y == 0:
            controls += 1
            distracted += int(bool(events))
        else:
            count[cue] += 1
            if not events:
                abstain.append(key)
            elif events[0][0] == y:
                successes.append((key, cue))
                latencies.append(events[0][1])
            else:
                reverse.append(key)
    if not seconds or not min(count.values()) or not controls:
        raise ValueError("insufficient paired rest, control or movement observations")
    recall = {k: sum(c == k for _, c in successes) / n for k, n in count.items()}
    return dict(
        threshold=threshold,
        valid_by_cue=count,
        recall=recall,
        balanced_recall=mean(recall.values()),
        rejected=abstain,
        reversed=reverse,
        invalid=invalid,
        rest_seconds=seconds,
        false_starts=false,
        false_per_min=60 * false / seconds,
        control_false=distracted,
        controls=controls,
        hits=[k for k, _ in successes],
        hit_latency_s={k: latency for (k, _), latency in zip(successes, latencies)},
        latency_p95_s=p95(latencies),
    )


def freeze(trials, method):
    choices = [score(trials, method, t) for t in GRID]
    # Controls are equally budgeted across all four methods. No test labels used.
    valid = [r for r in choices if r["false_per_min"] <= BUDGET_PER_MIN and r["control_false"] == 0]
    if not valid:
        raise ValueError("no train operating point within false-start budget")
    best = max(valid, key=lambda r: (r["balanced_recall"], -len(r["reversed"]), r["threshold"]))
    return best["threshold"]


def compare_sessions(sessions):
    return compare_aligned((session,synchronize(session)) for session in sessions)


def compare_aligned(synchronized):
    audit, matched, excluded = {}, defaultdict(dict), []
    for session,(status,rows) in synchronized:
        sid = session["session"]
        if not isinstance(sid, str) or not sid or sid in audit:
            raise ValueError("duplicate session")
        arm = session["condition"]
        if arm not in ("imagery", "attempt") or session["split"] not in ("train", "test"):
            raise ValueError("unexpected group or split")
        audit[sid] = status
        group = session["subject"], arm, session["side"]
        pair = matched[group]
        if session["split"] in pair:
            raise ValueError("duplicate split within subject and condition")
        pair[session["split"]] = (date.fromisoformat(session["day"]), rows, session)
    reports = []
    for group, pair in matched.items():
        if set(pair) != {"train", "test"} or any(row[1] is None for row in pair.values()):
            excluded.append(dict(group=group, reason="clock_or_unpaired"))
            continue
        a, b = pair["train"], pair["test"]
        if b[0] <= a[0]:
            raise ValueError("test day must be later than tuning day")
        train, test = prepare(a[2], a[1]), prepare(b[2], b[1])
        try:
            methods = {k: score(test, i, freeze(train, i)) for i, k in enumerate(METHODS)}
        except ValueError as err:
            excluded.append(dict(group=group, reason=str(err)))
            continue
        within = all(
            r["false_per_min"] <= BUDGET_PER_MIN and r["control_false"] == 0 for r in methods.values()
        )
        emg, eeg = methods["plus_emg"], methods["plus_eeg"]
        # No benefit figure on unmatched operating points. Always retain failure metrics.
        delta = eeg["balanced_recall"] - emg["balanced_recall"] if within else None
        reports.append(
            dict(
                subject=group[0],
                condition=group[1],
                side=group[2],
                methods=methods,
                train_day=str(a[0]),
                test_day=str(b[0]),
                within_budget=within,
                paired_recall_delta=delta,
            )
        )
    aggregate = []
    for condition, side in sorted({(r["condition"], r["side"]) for r in reports}):
        group = [r for r in reports if (r["condition"], r["side"]) == (condition, side)]
        deltas = [r["paired_recall_delta"] for r in group if r["within_budget"]]
        ok = len(deltas) == len(group)
        aggregate.append(
            dict(
                condition=condition,
                side=side,
                people=len(group),
                outside_budget=len(group) - len(deltas),
                worse=sum(d < 0 for d in deltas) if ok else None,
                mean_delta=mean(deltas) if ok else None,
                ci95=ci(deltas) if ok else None,
                decision="synthetic_only",
            )
        )
    return dict(audit=audit, people=reports, excluded=excluded, groups=aggregate)


def review_phase(row):
    """B21. Timing evidence, not a classifier of volition or biological effort."""
    if (
        number(row["duration_s"], "duration_s") <= 0
        or row["stage"] not in STAGES
        or index(row["side"], "side") not in (1, 2)
    ):
        raise ValueError("unknown phase or side")
    markers = {}
    for key in ("emg", "assist", "movement"):
        item = row[key]
        if item is None:
            markers[key] = None
            continue
        if (
            index(item["side"], "side") != row["side"]
            or item["session"] != row["session"]
            or item["clock"] != "aligned"
            or item["quality"] != "ok"
            or item["source"] != {"emg": "rms", "assist": "command", "movement": "readback"}[key]
        ):
            raise ValueError("phase marker not aligned or invalid source")
        # False means observed absence. None means no valid evidence.
        t = item["onset_s"]
        if t is not False and not 0 <= number(t, key) <= number(row["duration_s"], "duration_s"):
            raise ValueError("phase marker outside observation")
        markers[key] = t
    if type(row["completed"]) is not bool and row["completed"] is not None:
        raise ValueError("outcome must be boolean or null")
    if row["stage"] != "assisted" and markers["assist"] is not False and markers["assist"] is not None:
        raise ValueError("unexpected command during unassisted phase")
    if None in markers.values():
        state = "unknown"
    elif markers["movement"] is False:
        state = "emg_without_motion" if markers["emg"] is not False else "no_motion_seen"
    elif markers["assist"] is not False and markers["movement"] > markers["assist"]:
        state = "motion_after_command"
    else:
        state = "motion_seen"
    return dict(
        stage=row["stage"], side=row["side"], events=markers, state=state, completed=row["completed"]
    )


def cost(rows):
    """B22. Compare paired batches on the intersection of valid attempts."""
    groups = defaultdict(dict)
    for row in rows:
        key = row["subject"], row["batch"], row["side"], row["condition"]
        method = row["method"]
        if method not in METHODS or method in groups[key] or number(row["setup_s"], "setup_s") < 0:
            raise ValueError("bad costs or duplicate scheme")
        attempts = row["attempts"]
        if not isinstance(attempts, dict) or any(
            v is not None and type(v) is not bool for v in attempts.values()
        ):
            raise ValueError("expected boolean outcomes or null")
        index(row["recalibrations"], "recalibrations")
        groups[key][method] = row
    out = []
    for key, group in groups.items():
        baseline = group.get("gaze_motion")
        for method, row in group.items():
            outcomes = row["attempts"]
            base = baseline["attempts"] if baseline else {}
            common = [k for k, v in outcomes.items() if v is not None and base.get(k) is not None]
            delta = sum(outcomes[k] - base[k] for k in common) if common else None
            out.append(
                dict(
                    group=key,
                    method=method,
                    setup_s=row["setup_s"],
                    recalibrations=row["recalibrations"],
                    valid=sum(v is not None for v in outcomes.values()),
                    paired=len(common),
                    extra_hits=delta,
                    extra_setup_s=row["setup_s"] - baseline["setup_s"] if common else None,
                )
            )
    return out


def gaze_baseline(rows):
    """B18. Separate raw gaze, highlighted trials, refitting and loss."""
    groups = defaultdict(list)
    for row in rows:
        if (
            row["source"] not in ("raw", "highlight")
            or row["wear"] not in ("before", "after")
            or row["cue"] not in ("pick", "look", "switch")
            or type(row["tracked"]) is not bool
            or row["target"] not in ("cup1", "cup2", "cup3")
        ):
            raise ValueError("invalid gaze condition or head substitution")
        group = (row["subject"], row["source"], row["wear"], row["cue"])
        groups[group].append(row)
    out = []
    for group, trials in groups.items():
        lost = wrong = missed = 0
        times = []
        for trial in trials:
            if not trial["tracked"]:
                lost += 1
                continue
            hit = trial["first_selected"]
            if hit is None:
                missed += int(trial["cue"] != "look")
            elif hit not in ("cup1", "cup2", "cup3") or not 0 <= number(trial["time_s"], "time_s") <= 1:
                raise ValueError("invalid selection")
            elif hit != trial["target"] or trial["cue"] == "look":
                wrong += 1
            else:
                times.append(trial["time_s"])
        n = len(trials) - lost
        out.append(
            dict(
                group=group,
                valid=n,
                lost=lost,
                wrong=wrong,
                missed=missed,
                first_correct_fraction=len(times) / n if n and group[3] != "look" else None,
                latency_p95_s=p95(times),
            )
        )
    return out
