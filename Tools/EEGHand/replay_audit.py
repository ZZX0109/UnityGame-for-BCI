"""Compare one Unity session against its predictions, without scoring labels."""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path

IDENTITY = ("dataset", "subject", "session")
TOL = 1e-6


def check(ok, message):
    if not ok:
        raise ValueError(message)


def expected(data, session):
    rows = {}
    seq = 0
    for line, raw in enumerate(data.decode("utf-8-sig").splitlines(), 1):
        if not raw.strip():
            continue
        p = json.loads(raw)
        check(p["source"] == "prediction", f"line {line}: not a prediction")
        if session["mode"] == "legacy":
            seq += 1
            if p["run"] != session["run"]:
                continue
            check(p["subject"] == session["subject"], f"line {line}: subject mismatch")
            p = dict(seq=seq, trial_id=f"{p['run']}-{seq:03d}", time_s=p["time"],
                     duration_s=p["duration"], action=p["intent"], score=p["confidence"])
        else:
            check(p["schema"] == "eeg-hand/1" and p["mode"] == session["mode"] in ("class", "grip", "fingers")
                  and p["side"] == "R"
                  and all(p[k] == session[k] for k in IDENTITY)
                  and f"R{p['run']:02d}" == session["run"], f"line {line}: run mismatch")
            if p["mode"] == "grip":
                grip, = p["values"]
                check(type(grip) in (int, float) and 0 <= grip <= 1 and "score" not in p
                      and "action" not in p, f"line {line}: invalid grip")
                p.update(grip=grip, action="GRIP", score=-1)
            elif p["mode"] == "fingers":
                values = p.get("values")
                check(isinstance(values, list) and len(values) == 5 and
                      all(type(v) in (int, float) and 0 <= v <= 1 for v in values)
                      and set(p) == {*IDENTITY, "run", "trial_id", "seq", "time_s", "duration_s",
                                     "source", "schema", "mode", "side", "values"},
                      f"line {line}: invalid finger prediction")
                p.update(fingers=values, action="FINGERS", score=-1)
        check(p["seq"] not in rows, f"line {line}: duplicate seq")
        rows[p["seq"]] = dict(p, line=line)
    check(len(rows) == session["available"] > 0, "prediction count mismatch")
    return rows


def target(session, action, amplitude=None):
    if action in ("left", "rest", "NO_DATA"):
        return session["initial20"]
    if action in ("right", "both"):
        return session["fist20"]
    if action == "FINGERS":
        return [a if i % 4 == 3 else a + amplitude[i // 4] * (b - a)
                for i, (a, b) in enumerate(zip(session["open20"], session["fist20"], strict=True))]
    grip = amplitude if action == "GRIP" else session[action.lower() + "Grip"]
    return [a + grip * (b - a) for a, b in zip(session["open20"], session["fist20"], strict=True)]


def distance(a, b):
    check(len(a) == len(b) == 20 and all(map(math.isfinite, [*a, *b])), "invalid hand vector")
    return max(abs(x - y) for x, y in zip(a, b))


def windows(inventory, session, rows):
    data = json.loads(inventory.read_text(encoding="utf-8"))
    check(all(data[k] == session[k] for k in IDENTITY), "inventory identity mismatch")
    runs = [r for r in data["runs"] if f"R{r['run']:02d}" == session["run"]]
    check(len(runs) == 1, "missing or duplicate inventory run")
    run = runs[0]
    by_seq = {}
    check(len(run["windows"]) == len(rows), "inventory frame count mismatch")
    ecog = session["dataset"] == "MillerECoG"
    digit = session["dataset"] == "LeeUHD"
    origin = run.get("origin_sample", 0)
    if ecog:
        check(data.get("modality") == "ECoG" and run["sampling_hz"] == 1000
              and session["session"] == "ME" and session["mode"] == "fingers"
              and type(origin) is int and origin == run["windows"][0]["cue_sample"] - 1000
              and origin >= 0, "incorrect ECoG origin or modality")
    else:
        check(origin == 0, "unexpected scalp EEG time shift")
    if digit:
        check(session["session"] == "ME" and session["mode"] == "fingers"
              and session["subject"] == "S2" and run["sampling_hz"] == 600
              and data.get("modality") == "EEG" and data.get("glove") is False
              and list(rows) == list(range(1, 76)), "invalid single-finger command stream")
    for (seq, p), w in zip(rows.items(), run["windows"], strict=True):
        check(p["trial_id"] == w["trial_id"] and seq == w.get("seq", seq), "inventory trial mismatch")
        source_time = (w["stop_sample_exclusive"] - origin) / run["sampling_hz"]
        check(p["time_s"] >= source_time,
              f"{p['trial_id']}: prediction precedes window end")
        if digit:
            trial, phase = divmod(seq-1, 3)
            previous = run["windows"][3*trial]
            start = w["cue_sample"]
            expected_values = [0.5] * 5
            check(type(w["predicted_digit"]) is int and 0 <= w["predicted_digit"] < 5,
                  "invalid predicted digit")
            if phase == 1:
                expected_values[w["predicted_digit"]] = 0.
            check(w["trial_id"] == f"S2-{session['run']}-{trial+1:03}" and w["phase"] == phase
                  and w["predicted_digit"] == previous["predicted_digit"]
                  and start == previous["cue_sample"] and w["stop_sample_exclusive"] == start+1800
                  and "glove_sample" not in w and p["values"] == expected_values
                  and abs(p["time_s"]-source_time-(0., .5, 1.5)[phase]) < 1e-8
                  and p["duration_s"] == (.5, 1., .5)[phase], "wrong finger, phase or time")
        elif session["mode"] in ("grip", "fingers"):
            glove_time = (w["glove_sample"]-origin) / 1000 if ecog else w["glove_sample"] / 64
            check(p["time_s"] == source_time
                  and w["stop_sample_exclusive"] - w["start_sample"] == run["sampling_hz"]
                  and p["time_s"] == glove_time
                  and p["duration_s"] == 0.125, "unaligned continuous window")
            if ecog:
                check(w["slot"] == (seq-1) % 16 and
                      w["stop_sample_exclusive"] == w["cue_sample"] + 125*(w["slot"]+1),
                      "invalid ECoG slot")
        by_seq[seq] = w
    return by_seq


def audit(pred, folder, inventory=None):
    s = json.loads((folder / "session.json").read_text(encoding="utf-8"))
    source = {"MillerECoG": "ECOG_OFFLINE_PREDICTION", "LeeUHD": "EEG_DIGIT_COMMAND"}.get(
        s["dataset"], "EEG_OFFLINE_PREDICTION")
    check(s["source"] == source and s["side"] == "R" and
          s["mapping"] == "right-hand/1", "unexpected session type")
    data = pred.read_bytes()
    check(hashlib.sha256(data).hexdigest() == s["sha256"], "prediction hash mismatch")
    rows = expected(data, s)
    samples = windows(inventory, s, rows) if inventory else {}
    groups = {seq: [] for seq in rows}
    gap_count = 0
    position = -1
    seen = []
    with (folder / "control_trace.jsonl").open(encoding="utf-8") as trace:
        for number, line in enumerate(trace, 1):
            x = json.loads(line)
            seq = x["seq"]
            where = f"trace line {number}, seq {seq}"
            check(x["playback_s"] >= position, f"{where}: clock reversed")
            position = x["playback_s"]
            if seq:
                check(seq in rows, f"{where}: unknown prediction")
                p = rows[seq]
                if "grip" in p:
                    check(math.isclose(x["grip"], p["grip"], abs_tol=1e-8), f"{where}: grip mismatch")
                if "fingers" in p:
                    check(x.get("grip") == -1 and len(x.get("fingers", [])) == 5 and
                          all(math.isclose(a, b, abs_tol=1e-8)
                              for a, b in zip(x["fingers"], p["fingers"])), f"{where}: finger mismatch")
                check(all(x[k] == p[k] for k in ("trial_id", "action", "line")) and
                      all(math.isclose(x[k], p[k], abs_tol=1e-8) for k in ("time_s", "duration_s", "score")),
                      f"{where}: prediction mismatch")
                if not groups[seq]:
                    seen.append(seq)
                groups[seq].append(x)
                if x["kind"] == "skipped":
                    continue
                check(p["time_s"] <= position < p["time_s"] + p["duration_s"],
                      f"{where}: outside validity interval")
            else:
                check(x["action"] == "NO_DATA", f"{where}: expected NO_DATA")
                gap_count += x["kind"] == "applied"
            values = x.get("fingers") if x["action"] == "FINGERS" else x.get("grip")
            check(distance(x["requested20"], target(s, x["action"], values)) <= TOL,
                  f"{where}: incorrect right-hand target")
            check(abs(distance(x["applied20"], x["requested20"]) - x["maxDifference"]) <= TOL,
                  f"{where}: incorrect pose difference")
    check(seen == list(rows)[:len(seen)], "skipped or reordered prediction without a log entry")
    report = []
    for seq, p in rows.items():
        events = groups[seq]
        row = {k: s[k] for k in (*IDENTITY, "run")}
        row.update({k: p[k] for k in ("trial_id", "seq", "action", "score", "time_s", "duration_s")})
        if "grip" in p:
            row["grip"] = p["grip"]
        if "fingers" in p:
            row["fingers"] = p["fingers"]
        row.update(samples.get(seq, {}))
        row["status"] = "not_reached"
        report.append(row)
        if not events:
            continue
        failed = [e for e in events if e["kind"] in ("skipped", "rejected")]
        if failed:
            row.update(status=failed[0]["kind"], reason=failed[0]["reason"])
            continue
        first, *poses = events
        check(first["kind"] == "submit" and first["targetAccepted"] and poses
              and poses[0]["kind"] == "applied" and first["step"] == poses[0]["step"]
              and all(e["kind"] == "sample" for e in poses[1:]) and all(e["routed"] for e in poses),
              f"seq {seq}: no unique same-step route")
        delay = first["playback_s"] - p["time_s"]
        check(abs(delay - first["delay_s"]) <= 1e-8, f"seq {seq}: incorrect delay")
        # Earliest fixed step after which every remaining logged sample stays within tolerance.
        last_bad = max((i for i, e in enumerate(poses) if e["maxDifference"] > 0.02), default=-1)
        stable = poses[last_bad + 1] if last_bad + 1 < len(poses) else None
        final = poses[-1]
        gaps = [e["skinClearanceM"] for e in poses if e["contactObserved"]]
        row.update(status="applied", step=first["step"], playback_s=first["playback_s"],
                   delay_s=delay, observed_steps=len(poses),
                   settled_fixed_s=stable["fixed_s"] - first["fixed_s"] if stable else None,
                   final_difference=final["maxDifference"], min_clearance_m=min(gaps, default=None),
                   table_limited=any(e["tableLimited"] for e in poses),
                   held_or_bound=any(e["held"] or e["bindings"] for e in poses),
                   requested20=first["requested20"], final20=final["applied20"])
    summary = {k: s[k] for k in (*IDENTITY, "source", "run", "sha256", "revision", "speed", "available",
                                 "received", "submitted", "applied", "skipped", "rejected",
                                 "endReason", "restored")}
    applied = [r for r in report if r["status"] == "applied"]
    check(len(seen) == s["received"], "session received count mismatch")
    summary.update(audited=len(applied), no_data_intervals=gap_count, last_playback_s=position,
                   complete=len(applied) == s["available"] == s["submitted"] == s["applied"]
                   and s["skipped"] == s["rejected"] == 0 and s["endReason"] == "播放结束"
                   and s["restored"], settled=sum(r["settled_fixed_s"] is not None for r in applied),
                   max_delay_s=max((r["delay_s"] for r in applied), default=None),
                   max_final_difference=max((r["final_difference"] for r in applied), default=None),
                   held_or_bound=sum(r["held_or_bound"] for r in applied))
    return summary, report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pred", type=Path, required=True)
    parser.add_argument("--session", type=Path, required=True, help="Unity session directory")
    parser.add_argument("--inventory", type=Path, help="optional Ofner inventory.json")
    parser.add_argument("--out", type=Path)
    parser.add_argument("--require-complete", action="store_true")
    args = parser.parse_args()
    summary, report = audit(args.pred, args.session, args.inventory)
    out = args.out or args.session
    out.mkdir(parents=True, exist_ok=True)
    with (out / "replay.csv").open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=dict.fromkeys(k for r in report for k in r))
        writer.writeheader()
        writer.writerows(report)
    text = json.dumps(summary, indent=2, ensure_ascii=False, allow_nan=False)
    (out / "replay.json").write_text(text + "\n", encoding="utf-8")
    print(text)
    if args.require_complete and not summary["complete"]:
        raise SystemExit("Incomplete replay")


if __name__ == "__main__":
    main()
