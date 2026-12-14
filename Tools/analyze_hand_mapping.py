"""Compare paired XR Hands and Elena poses in tracking space (standard library only)."""
import argparse
import json
import math
from statistics import mean

TIPS = (5, 10, 15, 20, 25)  # zero-based XR Hands storage, not native OpenXR ID


def xyz(joint):
    return tuple(joint["position"][key] for key in "xyz")


def diff(a, b):
    return tuple(x - y for x, y in zip(a, b))


def angle(u, v):
    norm = math.hypot(*u) * math.hypot(*v)
    if norm < 1e-10:
        return None
    dot = sum(x*y for x, y in zip(u, v))
    return math.degrees(math.acos(max(-1, min(1, dot/norm))))


def stats(values):
    if not values:
        return None
    ordered = sorted(values)
    return {label: round(ordered[math.ceil(p*len(ordered))-1], 5)
            for label, p in (("p50", .5), ("p95", .95), ("max", 1))}


def report(path, window=None):
    last = {}
    errors = {i: [] for i in (0, *TIPS)}
    angles, costs, pre, post, age = [], [], [], [], []
    samples = {}
    jumps = rows = visible = 0
    with open(path, encoding="utf-8-sig") as source:
        for line in source:
            row = json.loads(line)
            rows += 1
            side, frame = row["side"], row["frame"]
            if not row["modelVisible"] or not all(row["valid"]):
                last.pop(side, None)
                continue
            visible += 1
            a, b = ([xyz(p) for p in row[key]] for key in ("tracked", "model"))
            for i in errors:
                errors[i].append(math.dist(a[i], b[i])*1000)
            directions = []
            for tip in TIPS:
                ids = (0 if tip == 5 else tip - 4, tip-3, tip-2, tip-1, tip)
                raw, mapped = ([diff(hand[j], hand[i]) for i, j in zip(ids, ids[1:])] for hand in (a, b))
                directions.extend(mapped[1:])
                for k in range(3):
                    x, y = angle(raw[k], raw[k+1]), angle(mapped[k], mapped[k+1])
                    if x is not None and y is not None:
                        angles.append(abs(x-y))
                if window and window[0] <= frame <= window[1]:
                    for key, value in (("xr", a[tip]), ("model", b[tip]), ("residual", diff(b[tip], a[tip]))):
                        samples.setdefault((side, tip, key), []).append(value)
            if side in last and last[side][0] == frame - 1:
                jumps += sum((angle(u, v) or 0) > 90 for u, v in zip(last[side][1], directions))
            last[side] = frame, directions
            if "mappingMs" in row:
                if side == "Left" and row.get("calibration") == 12:
                    costs.append(row["mappingMs"])
                pre.append(row["beforeDepthMm"])
                post.append(row["afterDepthMm"])
                if row.get("receivedFrame", -1) >= 0 and "live-hands-" in str(path):
                    age.append(frame - row["receivedFrame"])
    result = {
        "rows": rows, "visible_complete": visible,
        "wrist_mm": stats(errors[0]), "all_tips_mm": stats(sum((errors[i] for i in TIPS), [])),
        "tips_mm": {name: stats(errors[i]) for name, i in zip(("thumb","index","middle","ring","little"), TIPS)},
        "segment_angle_error_deg": stats(angles), "direction_jumps_over_90_deg": jumps,
        "mapping_ms_after_calibration": stats(costs), "callback_age_in_frames": stats(age),
        "proxy_before_mm": stats(pre), "proxy_after_mm": stats(post)
    }
    if window:
        # Includes actual movement. Only use a confirmed hold to assess static jitter.
        result["window"] = window
        for key in ("xr", "model", "residual"):
            squared = []
            for (_, _, group), points in samples.items():
                if group != key:
                    continue
                center = tuple(map(mean, zip(*points)))
                squared.extend(math.dist(point, center)**2 for point in points)
            result[key + "_rms_mm"] = round(math.sqrt(mean(squared))*1000, 5) if squared else None
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace")
    parser.add_argument("--hold", type=int, nargs=2, metavar=("FIRST", "LAST"))
    args = parser.parse_args()
    print(json.dumps(report(args.trace, args.hold), indent=2))
