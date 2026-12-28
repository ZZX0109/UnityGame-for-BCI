"""Offline R6 hand diagnostics. python -B grip.py [trial.jsonl] prints a JSON report.

One ordered trial per file. R6 Palm.slip, Tracker.peak_m and Rigid.gap use
metres. Negative gap indicates overlap. contacts counts sites, not fingers.
No force or intent is inferred from missing geometry.
An open command suppresses contact-loss alarms during separation. Neither
a missing sample nor a stale hold confirms separation. Re-arm on observed
separation followed by contact, fresh grip with contact, or an object change.

episodes: observed runs of a strict threshold exceedance or loss of all
previously observed contacts. start_ms and end_ms refer to samples, not an
interpolated crossing. duration_ms = end_ms - start_ms, including 0 for one
sample. peak_mm and peak_ms mark the first maximum. A contact loss instead
reports lost_contacts from the preceding frame. Missing metrics break their
own runs. ended_by records why tracking of a run stopped, not a recovery claim.

findings: one aggregate per reason, with raw observed_frames, episode counts,
sustained counts, observed spans and extrema. Unobserved metrics have null
durations and peaks. Durations concern separate channels and can overlap.
Sampling limits are offline review choices, not clinical thresholds.
"""
import argparse
import json
import math
from pathlib import Path

SLIP_MM = 8.0
DEPTH_MM = 3.0
MAX_GAP_MS = 60.0
SUSTAINED_MS = 40.0
CHANNELS = {
    "slip_over_8mm": "slip_mm",
    "penetration_over_3mm": "penetration_mm",
    "contact_lost": "contacts",
}


def _number(v):
    if type(v) not in (int, float):
        return None
    try:
        return float(v) if math.isfinite(v) else None
    except OverflowError:
        return None


def _mm(row, key, meter_key):
    value = _number(row.get(key))
    if value is None:
        value = _number(row.get(meter_key))
        if value is not None:
            value = _number(value * 1000)
    return value if value is not None and value >= 0 else None


def _geometry(s):
    graph = s.get("contact_map")
    if graph is None:
        graph = s.get("contacts")
    points = list(graph.values()) if isinstance(graph, dict) else graph
    n = len(points) if isinstance(points, list) else None
    if type(points) is int and points >= 0:
        n = points
    depth = _mm(s, "penetration_mm", "peak_m")
    if depth is None and isinstance(points, list) and points:
        depths = []
        for point in points:
            if not isinstance(point, dict):
                continue
            d = _mm(point, "penetration_mm", "penetration_m")
            gap = _number(point.get("gap"))
            if d is None and gap is not None:
                d = _number(max(0.0, -gap * 1000))
            if d is not None:
                depths.append(d)
        if len(depths) == n:
            depth = max(depths)
    return n, depth


def _text(v):
    return v if isinstance(v, str) and v else None


def _release(frame, obs, state):
    control = obs.get("control")
    stages = ("release", "released", "place", "done")
    actions = ("release", "released", "rest_release", "open")
    return (any(frame.get(k) in stages for k in ("stage", "phase"))
            or state.get("phase") in stages or obs.get("phase") in stages
            or frame.get("accepted_action") in actions or frame.get("action") in actions
            or frame.get("event") in actions
            or isinstance(control, dict) and control.get("release") is True)


def _extend(runs, episodes, row, reason, sustained_ms, lost=None):
    t = row["t_ms"]
    if reason not in runs:
        runs[reason] = dict(reason=reason, object_id=row["object_id"], start_ms=t,
                            samples=0, peak_mm=None, peak_ms=None,
                            lost_contacts=lost, ended_by="trace_end")
        episodes.append(runs[reason])
    run = runs[reason]
    duration = t - run["start_ms"]
    run.update(end_ms=t, duration_ms=duration, samples=run["samples"]+1,
               sustained=duration >= sustained_ms)
    value = row[CHANNELS[reason]]
    if reason != "contact_lost" and (run["peak_mm"] is None or value > run["peak_mm"]):
        run.update(peak_mm=value, peak_ms=t)


def _findings(episodes, series):
    for reason, key in CHANNELS.items():
        rows = [r for r in episodes if r["reason"] == reason]
        count = sum(r[key] is not None for r in series)
        peak = max((r for r in rows if r["peak_mm"] is not None),
                   key=lambda r: r["peak_mm"], default={})
        yield dict(reason=reason, observed_frames=count, episodes=len(rows),
                   sustained=sum(r["sustained"] for r in rows),
                   total_ms=sum(r["duration_ms"] for r in rows) if count else None,
                   longest_ms=max((r["duration_ms"] for r in rows), default=0 if count else None),
                   peak_mm=peak.get("peak_mm"), peak_ms=peak.get("peak_ms"),
                   max_lost_contacts=max((r["lost_contacts"] for r in rows
                                          if r["lost_contacts"] is not None), default=None))


def analyze(frames, *, max_gap_ms=MAX_GAP_MS, sustained_ms=SUSTAINED_MS):
    """Accept R6 trial.log frames, or unlock.py trace rows. Preserve gaps as null."""
    if not frames:
        raise ValueError("没有试次数据")
    for limit in (max_gap_ms, sustained_ms):
        if _number(limit) is None or limit <= 0:
            raise ValueError("时间阈值必须是有限正数（毫秒）")
    series, events = [], []
    episodes, runs = [], {}
    previous, active = None, set()
    releasing = False
    release_object = None
    separated = False
    identity = None
    ended = False
    unavailable = {"tracking", "tracking_or_support", "nonfinite", "wrist_or_signal_loss"}
    for i, f in enumerate(frames):
        if not isinstance(f, dict) or f.get("schema", "r6.trial/1") != "r6.trial/1":
            raise ValueError(f"第 {i+1} 帧格式错误")
        ident = tuple(f.get(k) for k in ("schema", "run_id", "trial_id", "source",
                                          "clock_id", "module", "side", "condition", "sha"))
        if ended or (identity is not None and ident != identity):
            raise ValueError(f"第 {i+1} 帧跨试次或在终止之后")
        identity = ident
        t = _number(f.get("sample_ms", f.get("ms")))
        if t is None or t < 0 or (series and t <= series[-1]["t_ms"]):
            raise ValueError(f"第 {i+1} 帧缺少有效递增时间")
        index = f.get("sample_index", i)
        if type(index) is not int or index < 0 or (i and index <= last_index):
            raise ValueError(f"第 {i+1} 帧序号错误")
        obs = f.get("state")
        if obs is not None and not isinstance(obs, dict):
            raise ValueError(f"第 {i+1} 帧状态格式错误")
        obs = obs or {}
        s = obs["palm"] if isinstance(obs.get("palm"), dict) else obs
        phase = _text(s.get("phase")) or _text(f.get("stage")) or _text(f.get("phase"))
        reason = _text(f.get("reason")) or _text(s.get("reason"))
        ended = bool(f.get("terminal") or f.get("event") in ("STOP", "cancel")
                     or f.get("outcome") not in (None, "running"))
        invalid = (f.get("valid") is False or reason in unavailable
                   or f.get("event") in ("STOP", "cancel"))
        count, depth = _geometry(s) if not invalid else (None, None)
        slip = None if invalid else _mm(s, "slip_mm", "slip")
        row = dict(t_ms=t, slip_mm=slip, penetration_mm=depth, contacts=count,
                   state=phase, object_id=_text(f.get("object_id")) or _text(s.get("id")))
        flags = []
        if reason:
            flags.append(reason)
        boundary = None
        if i and (index != last_index + 1 or t - series[-1]["t_ms"] > max_gap_ms):
            boundary = "sample_gap"
            flags.append("sample_gap")
        elif previous and previous["object_id"] != row["object_id"]:
            boundary = "object_change"
        if boundary:
            row["break_before"] = boundary
        if boundary or invalid:
            for run in runs.values():
                run["ended_by"] = boundary or ("stop" if ended else "missing")
            runs.clear()
            previous, active = None, set()
        last_index = index
        if not invalid:
            # Gaps interrupt measured spans, but cannot prove fingers have
            # opened. Scope the pending request separately from those spans.
            if releasing and row["object_id"] is not None:
                if release_object is not None and row["object_id"] != release_object:
                    releasing = False
                else:
                    release_object = row["object_id"]
            if _release(f, obs, s):
                if not releasing:
                    separated = False
                    release_object = row["object_id"]
                releasing = True
            elif releasing and count:
                fresh = any(v in ("grip", "close", "regrasp") for v in
                            (phase, f.get("accepted_action"), f.get("action"), f.get("event")))
                if separated or fresh:
                    releasing = False
            if releasing and count == 0:
                separated = True
            if phase == "slip" and not releasing:
                flags.append("slip")
            if phase == "drop" or s.get("drop") is True:
                flags.append("drop")
            prior_count = previous["contacts"] if previous else None
            # Cumulative slip may stay high after release or a drop. Keep the
            # raw series, but do not extend the gripping episode through it.
            triggered = {
                "slip_over_8mm": slip is not None and slip > SLIP_MM and count != 0,
                "penetration_over_3mm": depth is not None and depth > DEPTH_MM,
                "contact_lost": count == 0 and (prior_count or "contact_lost" in runs),
            }
            for code, above in triggered.items():
                exclude = releasing and code != "penetration_over_3mm"
                if exclude or not above:
                    if code in runs:
                        runs.pop(code)["ended_by"] = (
                            "release" if exclude else "missing" if row[CHANNELS[code]] is None
                            else "no_contact" if code == "slip_over_8mm" and count == 0
                            else "cleared")
                    continue
                flags.append(code)
                lost = prior_count if code == "contact_lost" else None
                if lost and s.get("table") is False and (s.get("intent") is True
                        or f.get("accepted_action") in ("hold", "grip")
                        or f.get("action") in ("hold", "grip")):
                    flags.append("unexpected_release")
                _extend(runs, episodes, row, code, sustained_ms, lost)
        for flag in dict.fromkeys(flags):
            if flag not in active:
                events.append(dict(t_ms=t, reason=flag))
        active = set(flags)
        previous = None if invalid else row
        series.append(row)

    def peak(key):
        return max((r[key] for r in series if r[key] is not None), default=None)

    summary = dict(frames=len(series), duration_ms=series[-1]["t_ms"]-series[0]["t_ms"],
                   source=_text(frames[0].get("source")), outcome=_text(frames[-1].get("outcome")),
                   events=len(events), max_slip_mm=peak("slip_mm"),
                   max_penetration_mm=peak("penetration_mm"),
                   missing={k: sum(r[k] is None for r in series)
                            for k in ("slip_mm", "penetration_mm", "contacts")})
    return dict(series=series, events=events, summary=summary,
                episodes=episodes, findings=list(_findings(episodes, series)),
                thresholds=dict(slip_mm=SLIP_MM, penetration_mm=DEPTH_MM,
                                max_gap_ms=max_gap_ms, sustained_ms=sustained_ms))


def demo_frames():
    """Synthetic failure fixture for the viewer, unrelated to any participant."""
    rows = []
    for i in range(101):
        n = 0 if i < 10 or i >= 86 else (1 if i >= 75 else 3)
        phase = ("approach" if i < 10 else "contact" if i < 20 else
                 "hold" if i < 65 else "slip" if i < 86 else "drop")
        depth = 0.001 + 0.003 * max(0, 1-abs(i-38)/3)
        contacts = [dict(gap=-depth*(1-k/5)) for k in range(n)]
        state = dict(contacts=contacts, phase=phase, table=i < 20 or i >= 95,
                     slip_mm=round(min(10.5, max(0, i-65)*0.5), 2))
        rows.append(dict(schema="r6.trial/1", trial_id="synthetic-cup", run_id="demo",
                         source="synthetic", object_id="cup", module="D", sample_index=i,
                         sample_ms=20*i, valid=True, state=state, accepted_action="hold" if i >= 20 else None,
                         outcome="failed" if i == 100 else "running", terminal=i == 100,
                         reason="lost_support" if i == 100 else ""))
    return rows


def read_jsonl(path):
    with Path(path).open(encoding="utf-8-sig") as f:
        return [json.loads(line) for line in f if line.strip()]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("file", nargs="?")
    parser.add_argument("--max-gap-ms", type=float, default=MAX_GAP_MS)
    parser.add_argument("--sustained-ms", type=float, default=SUSTAINED_MS)
    args = parser.parse_args()
    try:
        frames = read_jsonl(args.file) if args.file else demo_frames()
        print(json.dumps(analyze(frames, max_gap_ms=args.max_gap_ms,
                                 sustained_ms=args.sustained_ms),
                         ensure_ascii=False, allow_nan=False, indent=2))
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
