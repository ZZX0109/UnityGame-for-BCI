"""Pinned offline B08/B13/B20 review. Never connects to any device."""

import argparse
from collections import Counter, defaultdict
from dataclasses import asdict
from datetime import date
import hashlib
import json
from pathlib import Path
from statistics import mean
import numpy as np

from cue_review import GRID, BUDGET_PER_MIN, ci, compare_aligned, p95
from elbow import Arm, VERSION, number, G
from holdout import pool_trial, score_pooled
from motion import analyze, checksum, records
from sync_trials import LIMITS, STREAMS, STEP_S, align_streams, index

SOURCES = ("validation.py", "elbow.py", "motion.py", "holdout.py", "cue_review.py", "sync_trials.py")
PROTOCOL = "upper-limb-review/1"


def digest(value):
    data = json.dumps(value, sort_keys=True, allow_nan=False, separators=(",", ":")).encode()
    return hashlib.sha256(data).hexdigest()


def methods():
    return dict(
        code={
            k: hashlib.sha256(
                Path(__file__).with_name(k).read_bytes().replace(b"\r\n", b"\n")
            ).hexdigest()
            for k in SOURCES
        },
        score_grid=list(GRID),
        step_s=STEP_S,
        rest_per_min=BUDGET_PER_MIN,
        clock_limits=LIMITS.copy(),
    )


def example(task):
    plan = dict(
        schema=PROTOCOL,
        task=task,
        origin="synthetic",
        batch="fixture-a",
        frozen_on="2026-01-01",
        approval=None,
        subjects=["S1", "S2", "S3"],
        side=2,
        assisted=False,
        methods=methods(),
        train_day="2026-02-01",
        test_day="2026-02-02",
    )
    if task == "elbow":
        plan.update(
            action="fixed_shoulder_elbow_hold",
            arm=asdict(Arm()),
            instruments=dict(motion="unity", force="force", emg="emg", reference="dynamometer"),
            electrode_site="elbow-pair",
            train_kg=[0, 0.1, 0.2, 0.3],
            test_kg=[0.15, 0.25, 0.35],
            reference_error_nm=0.025,
            force_error_n=0.1,
            point_error_m=0.002,
            mae_limit_nm=0.25,
            min_improvement_nm=0.10,
            max_trial_error_nm=0.50,
            min_frames=10,
        )
    else:
        plan.update(
            conditions=["attempt", "imagery"],
            features="frozen-window-scores-v1",
            min_trials_per_direction=5,
            min_people=3,
        )
    return plan


def token(v):
    return isinstance(v, str) and bool(v.strip()) and len(v) <= 96


def verify_plan(plan):
    if (
        plan["schema"] != PROTOCOL
        or plan["origin"] not in ("synthetic", "deidentified")
        or not token(plan["batch"])
        or not plan["subjects"]
        or not all(token(v) for v in plan["subjects"])
        or len(set(plan["subjects"])) != len(plan["subjects"])
        or index(plan["side"], "side") not in (1, 2)
        or plan["assisted"] is not False
        or digest(plan["methods"]) != digest(methods())
        or (plan["origin"] == "deidentified" and not token(plan.get("approval")))
    ):
        raise ValueError("invalid protocol, source, offline authorization or implementation version")
    dates = [date.fromisoformat(plan[k]) for k in ("frozen_on", "train_day", "test_day")]
    if not dates[0] < dates[1] < dates[2]:
        raise ValueError("freeze before train, test on a later day")
    if plan["task"] == "elbow":
        arm = Arm(**plan["arm"])
        instruments = plan["instruments"]
        if (
            set(instruments) != {"motion", "force", "emg", "reference"}
            or len(set(instruments.values())) != 4
            or not all(token(v) for v in instruments.values())
            or not token(plan["electrode_site"])
            or plan["action"] != "fixed_shoulder_elbow_hold"
        ):
            raise ValueError("independent instruments and fixed elbow action required")
        masses = plan["train_kg"] + plan["test_kg"]
        if (
            min(len(plan["train_kg"]), len(plan["test_kg"])) < 2
            or min(number(v, "payload") for v in masses) < 0
            or len(set(masses)) != len(masses)
        ):
            raise ValueError("need distinct held-out loads")
        fields = (
            "reference_error_nm",
            "force_error_n",
            "point_error_m",
            "mae_limit_nm",
            "min_improvement_nm",
            "max_trial_error_nm",
        )
        if (
            min(number(plan[k], k) for k in fields) <= 0
            or index(plan["min_frames"], "frames") < 2
            or plan["mae_limit_nm"] > plan["max_trial_error_nm"]
        ):
            raise ValueError("invalid uncertainty or decision limits")
        # Conservative triangle bound on the known vertical load contribution only.
        error = (
            plan["reference_error_nm"]
            + plan["force_error_n"] * arm.reach_m
            + (max(masses) * G + plan["force_error_n"]) * plan["point_error_m"]
        )
        if error >= min(plan["mae_limit_nm"], plan["min_improvement_nm"]):
            raise ValueError("instrument uncertainty consumes MAE budget")
    elif plan["task"] == "cup":
        if (
            not token(plan["features"])
            or not plan["conditions"]
            or not set(plan["conditions"]) <= {"attempt", "imagery"}
            or len(set(plan["conditions"])) != len(plan["conditions"])
            or index(plan["min_people"], "min_people") < 2
            or len(plan["subjects"]) < plan["min_people"]
            or index(plan["min_trials_per_direction"], "trials") < 2
        ):
            raise ValueError("cup protocol requires matched groups")
    else:
        raise ValueError("unknown review task")
    return digest(plan)


def read(path):
    def unique(pairs):
        if len(pairs) != len(dict(pairs)):
            raise ValueError("duplicate JSON key")
        return dict(pairs)

    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique)


def get_file(root, spec, used):
    path = (root / spec["file"]).resolve()
    if not path.is_relative_to(root.resolve()) or not path.is_file():
        raise ValueError("missing file or path outside the custody directory")
    sha = checksum(path)
    if sha != spec["sha256"] or sha in used:
        raise ValueError("file changed or reused")
    used.add(sha)
    return path


def matched(plan, ledger):
    expected = {
        (subject, split, condition)
        for subject in plan["subjects"]
        for split in ("train", "test")
        for condition in (plan[split + "_kg"] if plan["task"] == "elbow" else plan["conditions"])
    }
    seen = set()
    sessions = set()
    for row in ledger["records"]:
        split = row["split"]
        condition = (
            number(row["payload_kg"], "payload") if plan["task"] == "elbow" else row["condition"]
        )
        k = row["subject"], split, condition
        if (
            k in seen
            or k not in expected
            or row["day"] != plan[split + "_day"]
            or index(row["side"], "side") != plan["side"]
            or row["batch"] != plan["batch"]
            or row["assisted"] is not False
            or not token(row["session"])
            or row["session"] in sessions
        ):
            raise ValueError("unexpected, duplicate or unmatched trial")
        seen.add(k)
        sessions.add(row["session"])
    if not expected or expected != seen:
        raise ValueError("incomplete matched schedule")


def elbow_review(plan, entries, root):
    arm = Arm(**plan["arm"])
    sensors = plan["origin"] == "deidentified"
    source = "sensor" if sensors else "synthetic"
    ids = plan["instruments"]
    pooled, used, metadata = [], set(), defaultdict(list)
    for e in entries:
        motion = get_file(root, e["motion"], used)
        loads = get_file(root, e["loads"], used)
        for key in ("reference_error_nm", "force_error_n", "point_error_m"):
            if not 0 <= number(e["uncertainty"][key], key) <= plan[key]:
                raise ValueError("calibration outside frozen uncertainty budget")
        for item in records(loads):
            if any(item[k] != e[k] for k in ("batch", "day", "subject", "session")):
                raise ValueError("loads not bound to planned trial")
        result = analyze(motion, loads, arm)
        if checksum(motion) != e["motion"]["sha256"] or checksum(loads) != e["loads"]["sha256"]:
            raise ValueError("record changed during review")
        valid = 0
        started = False
        net_torque = []
        for row in result["rows"]:
            if row["side"] != plan["side"]:
                continue
            if row["excluded"]:
                if started or row["excluded"] != ["segment_start"]:
                    raise ValueError("invalid, dynamic or unpaired motion frame")
                started = True
                continue
            channels = row["channels"]
            emg, ref = channels["emg"], channels["reference"]
            if (
                row["provenance"] != (6 if sensors else 2)
                or row["source"] != ids["motion"]
                or row["force_instrument"] != ids["force"]
                or emg["instrument"] != ids["emg"]
                or emg["electrode_site"] != plan["electrode_site"]
                or ref["instrument"] != ids["reference"]
                or ref["independent"] is not True
                or row["assisted"] is not False
                or row["load_origin"] != source
                or not row["allocation"]["balanced"]
                or len(row["forces"]) != 1
            ):
                raise ValueError("unmatched provenance, reference, EMG, load or balance")
            force = row["forces"][0]
            if (
                abs(force["along_m"] - arm.reach_m) > plan["point_error_m"]
                or abs(force["fx_n"]) > 1e-8
                or abs(force["fy_n"] + e["payload_kg"] * G) > plan["force_error_n"]
            ):
                raise ValueError("load outside frozen amount, vertical axis or lever budget")
            valid += 1
            net_torque.append(row["required_nm"])
        if valid < plan["min_frames"]:
            raise ValueError("too few eligible frames")
        entry = dict(e, date=e["day"], origin=source)
        pooled.append((entry, pool_trial(entry, dict(result, model=VERSION, origin="trace"))))
        if e["split"] == "test":
            metadata[e["subject"]].append((e["payload_kg"], pooled[-1][1][-1], mean(net_torque)))
    people = score_pooled(pooled)
    for report in people:
        observed = metadata[report["subject"]]
        predictions = report["predictions_nm"]["plus_model"]
        errors = [abs(p - y) for p, (_, y, _) in zip(predictions, observed)]
        report["test_payload_kg"] = [m for m, _, _ in observed]
        direct = [abs(q - y) for _, y, q in observed]
        report["unfitted_torque_mae_nm"] = mean(direct)
        report["unfitted_passes_budget"] = (
            mean(direct) <= plan["mae_limit_nm"] and max(direct) <= plan["max_trial_error_nm"]
        )
        report["failed_budget_kg"] = [
            m for (m, _, _), error in zip(observed, errors) if error > plan["max_trial_error_nm"]
        ]
        report["muscle_delta_ci95_nm"] = ci(report["paired_muscle_delta_nm"])
        report["signal_delta_ci95_nm"] = ci(report["paired_model_delta_nm"])
        passes = (
            report["unfitted_passes_budget"]
            and not report["failed_budget_kg"]
            and report["mae_nm"]["plus_model"] <= plan["mae_limit_nm"]
            and max(report["muscle_delta_ci95_nm"][1], report["signal_delta_ci95_nm"][1])
            <= -plan["min_improvement_nm"]
        )
        report["decision"] = "review_offline" if passes and sensors else "retain_baseline"
    return dict(people=people, control_enabled=False)


def cup_review(plan, entries, root):
    used, identity, aligned = set(), set(), []
    heldout = {}
    for e in entries:
        path = get_file(root, e["file_ref"], used)
        session = read(path)
        if checksum(path) != e["file_ref"]["sha256"]:
            raise ValueError("session changed during review")
        if (
            session["schema"] != "cup-clocks/1"
            or session["origin"] != plan["origin"]
            or session["features"] != plan["features"]
            or session["labels"] != "independent_cues"
            or session["assisted"] is not False
            or set(session["streams"]) != set(STREAMS)
            or any(
                session[k] != e[k]
                for k in ("subject", "condition", "side", "split", "day", "batch", "session")
            )
        ):
            raise ValueError("unpaired condition, labels or feature source")
        for name, stream in session["streams"].items():
            if (
                stream["origin"] != plan["origin"]
                or not token(stream["instrument"])
                or stream["role"] != "observed_feature"
                or any(stream[k] != e[k] for k in ("subject", "condition", "batch", "session", "day"))
            ):
                raise ValueError("missing simultaneous channel evidence")
            mark = name, digest(stream["packets"])
            if mark in identity:
                raise ValueError("stream duplicated across sessions")
            identity.add(mark)
        status, windows = align_streams(session)
        if not status["accepted"] or status["complete_windows"] != status["windows"]:
            raise ValueError("clock rejection or incomplete four-way pairing")
        cues = Counter(t["cue"] for t in session["trials"])
        if min(cues["open"], cues["close"]) < plan["min_trials_per_direction"]:
            raise ValueError("too few holdout or training cues")
        if e["split"] == "test":
            heldout[e["subject"], e["condition"]] = session["trials"]
        aligned.append((session, (status, windows)))
    result = compare_aligned(aligned)
    if result["excluded"] or not result["people"]:
        raise ValueError("unpaired sessions or infeasible training budget")
    if any(not p["within_budget"] for p in result["people"]):
        raise ValueError("test false-start budget exceeded; no gain report")
    group_latency = defaultdict(list)
    for person in result["people"]:
        a, b = [person["methods"][name] for name in ("plus_emg", "plus_eeg")]
        baseline, candidate = a["hit_latency_s"], b["hit_latency_s"]
        common = sorted(set(baseline) & set(candidate))
        if len(common) < 2:
            raise ValueError("not enough same-trial successes for latency comparison")
        latency = [candidate[k] - baseline[k] for k in common]
        trials = heldout[person["subject"], person["condition"]]
        # Pair open/close strata separately. A reversal and an abstention both
        # stay in the denominator, independently of the joint-hit latency subset.
        by_cue = [
            [int(t["id"] in candidate) - int(t["id"] in baseline) for t in trials if t["cue"] == cue]
            for cue in ("open", "close")
        ]
        rng = np.random.default_rng(820)
        sampled = [rng.choice(d, size=(1000, len(d))).mean(axis=1) for d in by_cue]
        person["paired_recall_ci95"] = np.percentile(np.mean(sampled, axis=0), [2.5, 97.5]).tolist()
        person.update(
            paired_hits=len(common),
            paired_latency_delta_s=mean(latency),
            paired_latency_delta_p95_s=p95(latency),
            paired_latency_ci95_s=ci(latency),
        )
        group_latency[person["condition"]].append(mean(latency))
    for group in result["groups"]:
        latency = group_latency[group["condition"]]
        group.update(
            mean_latency_delta_s=mean(latency),
            latency_ci95_s=ci(latency),
            slower_people=sum(d > 0 for d in latency),
        )
        if plan["origin"] == "deidentified":
            better = group["ci95"][0] > 0 and group["latency_ci95_s"][1] <= 0 and group["worse"] == 0
            group["decision"] = "review_offline" if better else "retain_baseline"
    result["control_enabled"] = False
    return result


def review(plan, ledger, root, plan_pin, ledger_pin):
    if (
        verify_plan(plan) != plan_pin
        or digest(ledger) != ledger_pin
        or ledger["protocol_pin"] != plan_pin
        or ledger["origin"] != plan["origin"]
        or ledger["schema"] != "upper-limb-ledger/1"
    ):
        raise ValueError("missing or altered protocol/ledger")
    matched(plan, ledger)
    fn = elbow_review if plan["task"] == "elbow" else cup_review
    return dict(
        fn(plan, ledger["records"], root),
        origin=plan["origin"],
        protocol_pin=plan_pin,
        ledger_pin=ledger_pin,
        task=plan["task"],
    )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest="action", required=True)
    new = actions.add_parser("template")
    new.add_argument("task", choices=("elbow", "cup"))
    freeze = actions.add_parser("freeze")
    freeze.add_argument("plan", type=Path)
    seal = actions.add_parser("seal")
    seal.add_argument("ledger", type=Path)
    run = actions.add_parser("run")
    run.add_argument("plan", type=Path)
    run.add_argument("ledger", type=Path)
    run.add_argument("--plan-pin", required=True)
    run.add_argument("--ledger-pin", required=True)
    opt = parser.parse_args()
    try:
        if opt.action == "template":
            print(json.dumps(example(opt.task), indent=2))
        elif opt.action == "freeze":
            print(verify_plan(read(opt.plan)))
        elif opt.action == "seal":
            print(digest(read(opt.ledger)))
        else:
            report = review(
                read(opt.plan), read(opt.ledger), opt.ledger.parent, opt.plan_pin, opt.ledger_pin
            )
            print(json.dumps(report, indent=2, allow_nan=False))
    except (ValueError, TypeError, KeyError, OSError, ArithmeticError) as ex:
        parser.error(str(ex))


if __name__ == "__main__":
    main()
