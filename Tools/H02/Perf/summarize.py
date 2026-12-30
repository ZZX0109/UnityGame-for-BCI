"""Summarize a completed or interrupted LL01 H02 Android profile, read-only.

Python 3.10+, no third-party modules. Does not connect to any device.
FrameTimingManager timestamps are asynchronous and are not joined to the
current frame's LOD. Values reported by OpenXR stay in separate columns.
"""
from array import array
from collections import Counter, defaultdict, namedtuple
from hashlib import sha256
import argparse
import csv
import json
import math
from pathlib import Path
import struct
import sys

HEAD = struct.Struct("<4sIII")
FRAME = struct.Struct("<id7fQ4q6i")
Row = namedtuple("Row", "seq elapsed_s interval_ms cpu_frame_ms cpu_main_ms gpu_frame_ms "
                 "xr_app_gpu_ms refresh_hz distance_m timing_stamp draw_calls triangles "
                 "texture_bytes allocated_bytes xr_drops body forced_lod visible_mask trial light")
METRICS = Row._fields[2:9] + Row._fields[10:15]
COUNTERS = {"draw_calls", "triangles", "texture_bytes", "allocated_bytes", "xr_drops"}
GROUP_METRICS = ("draw_calls", "triangles", "texture_bytes", "allocated_bytes", "xr_app_gpu_ms")


def demand(condition, message):
    if not condition:
        raise ValueError(message)


def metric(samples, frame_count):
    if not samples:
        return {"samples": 0, "coverage": 0, "mean": None, "p95": None, "peak": None}
    values = sorted(samples)
    size = len(values)
    return {
        "samples": size, "coverage": round(size / frame_count, 6),
        "mean": round(math.fsum(values) / size, 5),
        "p95": round(values[math.ceil(.95 * size) - 1], 5),
        "peak": round(values[-1], 5)
    }


def interval_stats(intervals):
    values = metric(intervals, len(intervals))
    values["fps"] = round(1000 * len(intervals) / math.fsum(intervals), 4)
    return values


def read_status(folder):
    start = json.loads((folder / "start.json").read_text(encoding="utf-8-sig"))
    demand(start["version"] == "ll01-h02.1" and start["status"] == "running",
           "Invalid start metadata")
    demand(start["applicationId"] == "com.neuralife.ll01.h02profile" and
           start["platform"] == "Android" and start["runningDisplay"] is True,
           "Expected a dedicated Android build and active XR display")
    demand(any("pico" in str(start.get(k, "")).lower() for k in ("manufacturer","brand","model")),
           "No PICO identifier in Android device metadata")
    demand(start["buildGuid"] and 60 <= start["durationSeconds"] <= 7200,
           "Missing build GUID or invalid capture duration")
    end = folder / "end.json"
    if not end.exists():
        return {**start, "status":"missing_end"}
    final = json.loads(end.read_text(encoding="utf-8-sig"))
    for key in start.keys() - {"status", "sampledSeconds", "frames", "endedUtc"}:
        demand(final[key] == start[key], f"Conflicting {key} between start and end")
    return final


def rows(stream):
    demand(stream.read(HEAD.size) == HEAD.pack(b"H02T", 1, FRAME.size, 0), "Unexpected header")
    previous = 0.0
    stamp = 0
    seq = 0
    while chunk := stream.read(FRAME.size):
        demand(len(chunk) == FRAME.size, "Truncated frame")
        r = Row(*FRAME.unpack(chunk))
        seq += 1
        demand(r.seq == seq and math.isfinite(r.elapsed_s) and r.elapsed_s > previous,
               f"Nonconsecutive frame index or time at {seq}")
        demand(math.isclose(r.interval_ms, 1000 * (r.elapsed_s - previous), rel_tol=1e-5, abs_tol=1e-4),
               f"Incorrect frame duration at {seq}")
        previous = r.elapsed_s
        demand(r.body in (0,1) and r.forced_lod in (-1,0,1,2) and 0 <= r.visible_mask <= 7
               and r.light in (0,1,2) and r.trial in (10,11), f"Invalid scene tags at {seq}")
        if r.timing_stamp:
            demand(r.timing_stamp > stamp, f"Stale timing at {seq}")
            stamp = r.timing_stamp
        else:
            demand(r.cpu_frame_ms == r.cpu_main_ms == r.gpu_frame_ms == -1,
                   f"Untimestamped FrameTiming values at {seq}")
        for k in METRICS:
            v = getattr(r, k)
            demand(v == -1 or (math.isfinite(v) and (v > 0 or k == "xr_drops" and v == 0)),
                   f"Invalid {k} at {seq}")
        yield r


def summarize(folder, raw=None):
    meta = read_status(folder)
    warnings = []
    if meta["status"] != "complete":
        warnings.append("interrupted_or_in_progress")
    counters = {k:array("q" if k in COUNTERS else "d") for k in METRICS}
    lod_intervals = defaultdict(lambda: array("d"))
    lod_metrics = defaultdict(lambda:{k:array("q" if k in COUNTERS else "d") for k in GROUP_METRICS})
    seen = defaultdict(Counter)
    per_minute = defaultdict(lambda: array("d"))
    per_minute_used = defaultdict(lambda: array("q"))
    per_minute_textures = defaultdict(lambda: array("q"))
    switches, last_visible = Counter(), None
    refresh_histogram = Counter()
    bad_refresh = 0
    total = 0
    if raw:
        raw.writerow(Row._fields)
    path = folder / "frames.bin"
    with path.open("rb") as f:
        for r in rows(f):
            total += 1
            if raw:
                raw.writerow(["" if n == -1 and k in METRICS else n for k, n in zip(Row._fields,r)])
            for k,values in counters.items():
                v = getattr(r, k)
                if v != -1:
                    values.append(v)
            if r.refresh_hz > 0:
                refresh_histogram[str(round(r.refresh_hz, 2))] += 1
                if r.interval_ms > 1000 / r.refresh_hz:
                    bad_refresh += 1
            group = f"body{r.body}/" + ("auto" if r.forced_lod == -1 else f"forced{r.forced_lod}")
            lod_intervals[group].append(r.interval_ms)
            for k,values in lod_metrics[group].items():
                v = getattr(r, k)
                if v != -1:
                    values.append(v)
            seen[group][str(r.visible_mask)] += 1
            if r.forced_lod == -1 and r.visible_mask in (1,2,4):
                if last_visible and last_visible != (r.body, r.visible_mask) and last_visible[0] == r.body:
                    switches[group] += 1
                last_visible = (r.body,r.visible_mask)
            elif r.forced_lod != -1 or r.visible_mask == 0:
                last_visible = None
            minute = int(max(0, r.elapsed_s - .001 * r.interval_ms) / 60)
            per_minute[minute].append(r.interval_ms)
            if r.allocated_bytes > 0:
                per_minute_used[minute].append(r.allocated_bytes)
            if r.texture_bytes > 0:
                per_minute_textures[minute].append(r.texture_bytes)
    demand(total, "No frames")
    if meta["status"] != "missing_end":
        demand(total == meta["frames"] and abs(meta["sampledSeconds"] - r.elapsed_s) <= .005,
               "End metadata does not describe the frame stream")
        if meta["status"] == "complete":
            demand(r.elapsed_s >= meta["durationSeconds"], "Early stop marked complete")
    if r.elapsed_s < 1800:
        warnings.append("less_than_default_30_minute_study")
    if meta["development"]:
        warnings.append("development_build")
    for k,values in counters.items():
        if not values:
            warnings.append("unavailable_" + k)
        elif len(values) < total:
            warnings.append("partial_" + k)
    for body in range(2):
        for lod in range(3):
            key = f"body{body}/forced{lod}"
            if not seen.get(key, {}).get(str(1 << lod), 0):
                warnings.append("no_matching_visibility_" + key)
        key = f"body{body}/auto"
        if switches[key] == 0:
            warnings.append("no_observed_lod_switch_" + key)
    intervals = counters["interval_ms"]
    metrics = {k:metric(v,total) for k,v in counters.items()}
    f_summary = interval_stats(intervals)
    if len(refresh_histogram) == 1 and len(counters["refresh_hz"]) == total:
        hz = metrics["refresh_hz"]["mean"]
        budget = 1000 / hz
        frame_comparison = {
            "refresh_hz": hz, "budget_ms": round(budget, 5),
            "fps_difference_from_hz": round(f_summary["fps"] - hz, 4),
            "interval_p95_minus_budget_ms": round(f_summary["p95"] - budget, 5)
        }
    else:
        frame_comparison = None
        warnings.append("no_single_refresh_budget")
    minutes = [{"minute":i+1, "interval_ms":interval_stats(v),
                "allocated_bytes":metric(per_minute_used[i],len(v)),
                "texture_bytes":metric(per_minute_textures[i],len(v))}
               for i,v in sorted(per_minute.items())]
    with path.open("rb") as f:
        digest = sha256()
        while buf := f.read(1024 * 1024):
            digest.update(buf)
    return {
        "measurementOnly": True, "source":meta, "frames":total,
        "frameFileSHA256":digest.hexdigest(), "observedSeconds":round(r.elapsed_s,5),
        "steadyFpsIncludingSwitches":f_summary["fps"], "metrics":metrics,
        "refreshHzCounts":dict(refresh_histogram), "refreshComparison":frame_comparison,
        "intervalsLongerThanRefreshPeriod":bad_refresh if refresh_histogram else None,
        "xrReportedDrops":sum(counters["xr_drops"]) if counters["xr_drops"] else None,
        "levels":{k:{"interval_ms":interval_stats(v), "visibilityMasks":dict(seen[k]),
                     "previousFrameMetrics":{m:metric(a,len(v)) for m,a in lod_metrics[k].items()},
                     "autoSingleLevelChanges":switches[k] if k.endswith("/auto") else None}
                  for k,v in sorted(lod_intervals.items())},
        "minuteTrend":minutes, "limitations":warnings
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=Path)
    parser.add_argument("--csv", type=Path, help="Also write a new per-frame CSV")
    options = parser.parse_args()
    try:
        if options.csv:
            with options.csv.open("x", encoding="utf-8", newline="") as sink:
                report = summarize(options.run, csv.writer(sink))
        else:
            report = summarize(options.run)
        print(json.dumps(report, allow_nan=False, indent=2))
        sys.exit(0 if report["source"]["status"] == "complete" else 2)
    except (KeyError, TypeError, ValueError, OSError, struct.error) as e:
        sys.exit("Invalid recording: " + str(e))
