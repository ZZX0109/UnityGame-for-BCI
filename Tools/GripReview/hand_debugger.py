"""Render an anonymous, local-only replay of BareHandDualArmRig.ContactFrame."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path

from w02 import HERE, number, p95, rows_from

LAYERS = ("tracked", "preDisplay", "corrected", "model")
SIDES = ("Left", "Right")
JOINTS = 26


def mm(pose):
    xyz = [pose["position"][axis] for axis in "xyz"]
    if not all(number(x) and abs(x) < 100 for x in xyz):
        raise ValueError("invalid tracking-space position")
    return [round(v * 1000, 3) for v in xyz]


def summarize(row, prior):
    if row.get("units") != "m" or row.get("side") not in SIDES:
        raise ValueError("expect tracking-space metres and Left/Right")
    valid = row.get("valid")
    if (not isinstance(valid, list) or len(valid) != JOINTS or any(type(v) is not bool for v in valid)
            or type(row.get("modelVisible")) is not bool):
        raise ValueError("invalid 26-joint visibility data")
    seq = row.get("dynamicSequence")
    if type(seq) is not int or not number(row.get("time")):
        raise ValueError("missing sequence or time")
    alerts = []
    if prior is not None:
        if row["time"] < prior["time"]:
            alerts.append("时钟倒退")
        if row["frame"] > prior["frame"] + 1:
            alerts.append("帧号间隔")
        if seq == prior["dynamicSequence"]:
            alerts.append("输入序号重复")
        elif seq < prior["dynamicSequence"]:
            alerts.append("序号回退")
        if row.get("trackingToWorld") != prior.get("trackingToWorld"):
            alerts.append("原点矩阵变化")
    received = row.get("receivedTime")
    age = None
    if number(received) and received >= 0:
        age = round((row["time"] - received) * 1000, 3)
        if age < 0 or age >= 150:
            alerts.append("帧龄异常")
    if not all(valid):
        alerts.append("关节缺测")
    if not row["modelVisible"]:
        alerts.append("模型隐藏")
    points = {}
    for name in LAYERS:
        poses = row.get(name)
        if name != "tracked" and (not poses or not row["modelVisible"]):
            points[name] = [None] * JOINTS
            continue
        if not isinstance(poses, list) or len(poses) != JOINTS:
            raise ValueError(f"invalid {name} count")
        points[name] = [mm(pose) if ok else None for pose, ok in zip(poses, valid)]
    # Depth values are diagnostics of display proxies, including self-contacts.
    # The runtime writes zero when a model is hidden; never count that as success.
    depths = []
    for key in ("beforeDepthMm", "afterDepthMm", "maxCorrectionMm"):
        value = row.get(key)
        depths.append(round(value, 3) if number(value) and all(valid) and row["modelVisible"] else None)
    wrist = points["tracked"][0]
    mapped = points["model"][0]
    correction = [round(math.dist(a, b), 3) if a and b else None
                  for a, b in zip(points["preDisplay"], points["corrected"])]
    orientation = None
    if wrist:
        rot = row["tracked"][0].get("rotation")
        if isinstance(rot, dict) and all(number(rot.get(k)) for k in "xyzw"):
            q = [rot[k] for k in "xyzw"]
            norm = math.hypot(*q)
            if .99 < norm < 1.01:
                x, y, z, w = (v / norm for v in q)
                orientation = [[1-2*(y*y+z*z), 2*(x*y+z*w), 2*(x*z-y*w)],
                               [2*(x*y-z*w), 1-2*(x*x+z*z), 2*(y*z+x*w)],
                               [2*(x*z+y*w), 2*(y*z-x*w), 1-2*(x*x+y*y)]]
    return dict(seq=seq, age=age, alerts=alerts, visible=row["modelVisible"], count=sum(valid),
                correction=correction, depth=depths, axes=orientation,
                wristError=round(math.dist(wrist, mapped), 3) if wrist and mapped else None,
                layers=points)


def replay(records):
    frames, previous = {}, {}
    scope = None
    origins = {}
    for row in records:
        if not any(k in row for k in ("preDisplay", "modelVisible", "beforeDepthMm")):
            continue
        side, frame = row.get("side"), row.get("frame")
        if type(frame) is not int or frame < 0:
            raise ValueError("invalid frame")
        identity = tuple(row.get(k) for k in ("build", "source", "session", "trial", "clock"))
        if scope is not None and scope != identity:
            raise ValueError("multiple builds, sessions or time bases: split before review")
        scope = identity
        if frame in frames and side in frames[frame]:
            raise ValueError("duplicate frame/side")
        if previous.get(side, {}).get("frame", -1) >= frame:
            raise ValueError("nonmonotonic frame")
        sample = summarize(row, previous.get(side))
        frames.setdefault(frame, {})[side] = sample
        previous[side] = row
        # Store only derived offsets, no device IDs or world transforms.
        origins.setdefault(side, row["time"])
        sample["elapsed"] = round(row["time"] - origins[side], 4)
    if not frames:
        raise ValueError("no W02 ContactFrame rows")
    summary = {}
    ordered = []
    for frame, hands in sorted(frames.items()):
        alerts = []
        for side in SIDES:
            alerts.extend(side + " " + alert for alert in hands.get(side, {}).get("alerts", ["缺记录"]))
        ordered.append(dict(frame=frame, hands=hands, alerts=alerts))
    for side in SIDES:
        rows = [x[side] for x in frames.values() if side in x]
        summary[side] = dict(rows=len(rows), absent=len(frames)-len(rows),
                             anomalies=dict(Counter(a for r in rows for a in r["alerts"])),
                             afterP95Mm=p95([r["depth"][1] for r in rows if r["depth"][1] is not None]),
                             usableDepths=sum(r["depth"][1] is not None for r in rows))
    return dict(frames=ordered, summary=summary, firstAlert=next(
        (r["frame"] for r in ordered if r["alerts"]), None))


def demo():
    """Synthetic points in W02 storage order. Not a physiological trajectory."""
    for frame in range(100, 112):
        for side, sign in zip(SIDES, (-1, 1)):
            base = sign * (.11 - (frame-100) * .004)
            xy = [(0, -.055), (0, 0), (-.034, -.024), (-.05, -.012), (-.064, .006), (-.075, .021)]
            for finger in range(4):
                xy.extend([((finger-1.5)*(.015 + j*.002), -.019 + j*(.032-finger*.001))
                           for j in range(5)])
            def layer(correction):
                return [dict(position=dict(x=base + sign*x + (sign*correction if i == 5 else 0),
                                           y=y, z=i*.0003),
                             rotation=dict(x=0, y=0, z=0, w=1))
                        for i, (x,y) in enumerate(xy)]
            valid = [True]*JOINTS
            if frame == 103 and side == "Left":
                valid[10] = False
            hidden = frame == 108 and side == "Right"
            yield dict(side=side, frame=frame, units="m", source="synthetic/test", valid=valid,
                       dynamicSequence=104 if frame == 105 else frame, time=frame*.02,
                       receivedTime=frame*.02-(.22 if frame == 105 else .01),
                       modelVisible=not hidden, tracked=layer(0), preDisplay=layer(.001),
                       corrected=layer(.005), model=layer(.007),
                       trackingToWorld={"e03": int(frame >= 110)},
                       beforeDepthMm=0 if hidden else 5, afterDepthMm=0 if hidden else 1,
                       maxCorrectionMm=0 if hidden else 4)


def render(data, synthetic=False):
    payload = json.dumps(dict(data, synthetic=synthetic), allow_nan=False,
                         ensure_ascii=False, separators=(",", ":")).replace("<", "\\u003c")
    return (HERE / "viewer.html").read_text(encoding="utf-8").replace("/*DATA*/null", payload)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--demo", action="store_true")
    source.add_argument("--input", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    try:
        data = replay(demo() if args.demo else rows_from(args.input))
        content = render(data, args.demo)
        with args.output.open("x", encoding="utf-8") as html:
            html.write(content)
        print(json.dumps(dict(firstAlert=data["firstAlert"], summary=data["summary"]),
                         ensure_ascii=False))
    except (ValueError, KeyError, TypeError, OSError) as e:
        parser.error(str(e))


if __name__ == "__main__":
    main()
