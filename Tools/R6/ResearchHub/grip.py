"""Offline R6 hand diagnostics. python -B grip.py [trial.jsonl] prints a JSON report.

One ordered trial per file. R6 Palm.slip, Tracker.peak_m and Rigid.gap use
metres. Negative gap indicates overlap. contacts counts sites, not fingers.
No force or intent is inferred from missing geometry.
"""
import argparse
import json
import math
from pathlib import Path

SLIP_MM = 8.0
DEPTH_MM = 3.0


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


def analyze(frames):
    """Accept R6 trial.log frames, or unlock.py trace rows. Preserve gaps as null."""
    if not frames:
        raise ValueError("没有试次数据")
    series, events = [], []
    previous, active = None, set()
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
        invalid = f.get("valid") is False or reason in unavailable
        count, depth = _geometry(s) if not invalid else (None, None)
        slip = None if invalid else _mm(s, "slip_mm", "slip")
        row = dict(t_ms=t, slip_mm=slip, penetration_mm=depth, contacts=count,
                   state=phase, object_id=_text(f.get("object_id")) or _text(s.get("id")))
        flags = []
        if reason:
            flags.append(reason)
        if i and index != last_index + 1:
            flags.append("sample_gap")
            previous, active = None, set()
        last_index = index
        if not invalid:
            if slip is not None and slip > SLIP_MM:
                flags.append("slip_over_8mm")
            if depth is not None and depth > DEPTH_MM:
                flags.append("penetration_over_3mm")
            if phase == "slip":
                flags.append("slip")
            if phase == "drop" or s.get("drop") is True:
                flags.append("drop")
            ctrl = obs.get("control")
            release = (phase in ("release", "released", "place", "done")
                       or f.get("accepted_action") in ("release", "rest_release", "open")
                       or f.get("action") in ("release", "open")
                       or isinstance(ctrl, dict) and ctrl.get("release") is True)
            if (previous and previous["object_id"] == row["object_id"]
                    and previous["contacts"] and count == 0 and not release):
                flags.append("contact_lost")
                if s.get("table") is False and (s.get("intent") is True
                        or f.get("accepted_action") in ("hold", "grip")):
                    flags.append("unexpected_release")
        for flag in dict.fromkeys(flags):
            if flag not in active:
                events.append(dict(t_ms=t, reason=flag))
        active = set(flags)
        previous = row
        series.append(row)

    def peak(key):
        return max((r[key] for r in series if r[key] is not None), default=None)

    summary = dict(frames=len(series), duration_ms=series[-1]["t_ms"]-series[0]["t_ms"],
                   source=_text(frames[0].get("source")), outcome=_text(frames[-1].get("outcome")),
                   events=len(events), max_slip_mm=peak("slip_mm"),
                   max_penetration_mm=peak("penetration_mm"),
                   missing={k: sum(r[k] is None for r in series)
                            for k in ("slip_mm", "penetration_mm", "contacts")})
    return dict(series=series, events=events, summary=summary)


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
    path = parser.parse_args().file
    try:
        print(json.dumps(analyze(read_jsonl(path) if path else demo_frames()),
                         ensure_ascii=False, allow_nan=False, indent=2))
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
