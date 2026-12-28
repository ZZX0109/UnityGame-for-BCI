"""Summarize MeshContinuitySurvey. Maxima locate jumps, never infer a passing grasp."""
import csv
import math
import json
import argparse
from pathlib import Path


def motion(records, scenario):
    # Never join endpoints across discontinuous support or a change of owner.
    start = previous = None
    counted = 0
    translation = angle = None
    for index, row in enumerate(records, 1):
        if row["scenario_id"] != scenario or row["fixed_step_index"] != index:
            raise ValueError(f"{scenario}: wrong replay or missing record {index}")
        if not row["manipulation_counted"]:
            previous = None
            continue
        counted += 1
        if not row["has_owner"] or not row["binding_generation"]:
            raise ValueError("Credited motion without ownership")
        key = (row["object_id"], row["binding_generation"], row["stage_index"])
        point = tuple(row["actual_palm_relative_position_m"][k] for k in "xyz")
        q = tuple(row["actual_palm_relative_rotation_xyzw"][k] for k in "xyzw")
        if not all(map(math.isfinite, point + q)) or abs(math.hypot(*q)-1) > .001:
            raise ValueError("Invalid relative pose")
        if key != previous:
            start = point, q
        else:
            translation = max(translation or 0., math.dist(point, start[0])*1000)
            dot = abs(sum(a*b for a,b in zip(q, start[1]))) / (math.hypot(*q)*math.hypot(*start[1]))
            angle = max(angle or 0., math.degrees(2*math.acos(min(1.,dot))))
        previous = key
    return dict(creditedRecords=counted, contiguousPalmMm=translation, contiguousPalmDeg=angle)


def check_snapshot(row, records, previous_index):
    index = int(row["record"])
    if not 1 <= index <= len(records) or index not in (previous_index, previous_index + 1):
        raise ValueError("Missing or reordered replay observation")
    record = records[index - 1]
    # "bound" is sampled from the executor after the step. Keep it
    # independent so an actual lag in clearing authority remains measurable.
    for key, source in (("phase", "phase"), ("object", "object_id"), ("owned", "has_owner"),
                        ("generation", "binding_generation"), ("active", "active_finger_mask"),
                        ("requested", "requested_finger_mask")):
        if row[key] != str(record[source]):
            raise ValueError(f"Step {row['step']} differs from record {index} in {key}")
    return index


def vertex_regions(rows):
    """Classify the deepest vertex per step, independently of triangle depth."""
    result = dict(firstVertexInside="", worstVertex="", worstRegion="",
                  nonDistalDeepestSteps="", unrequestedDeepestSteps="")
    if not ({"nearestVertex", "distalFinger"} & rows[0].keys()):
        return result
    other = passive = 0
    worst = 0.
    for row in rows:
        vertex = int(row["nearestVertex"])
        finger = int(row["distalFinger"])
        gap = float(row["vertexGapMm"])
        if vertex < 0 or not -1 <= finger <= 4 or not math.isfinite(gap):
            raise ValueError("Invalid vertex attribution")
        if gap >= 0:
            continue
        if not result["firstVertexInside"]:
            result["firstVertexInside"] = row["step"]
        if finger == -1:
            other += 1
        elif not (int(row["requested"]) & (1 << finger)):
            passive += 1
        if gap < worst:
            worst = gap
            result["worstVertex"] = vertex
            result["worstRegion"] = ("nonDistal", "thumb", "index", "middle", "ring", "little")[finger + 1]
    result.update(nonDistalDeepestSteps=other, unrequestedDeepestSteps=passive)
    return result


def table_contact(rows):
    """No geometry reading is unknown. A negative plane gap alone is not overlap."""
    depths = []
    ignored = 0
    plane = []
    for row in rows:
        gap = float(row.get("tableGapMm", "nan"))
        if math.isfinite(gap):
            plane.append(gap)
        depth = row.get("tableOverlapMm", "")
        flag = row.get("tablePairIgnored", "")
        if depth == flag == "":
            continue
        mm = float(depth)
        if flag not in ("True", "False") or not math.isfinite(mm) or mm < 0:
            raise ValueError("Invalid table overlap or ignored-pair flag")
        depths.append(mm)
        ignored += flag == "True"
    return dict(tablePlaneSamples=len(plane),
                belowPlaneSteps=sum(g < 0 for g in plane) if plane else "",
                tablePlaneMinMm=min(plane, default=""),
                tablePairSamples=len(depths),
                tableOverlapSteps=sum(d > 0 for d in depths) if depths else "",
                tablePeakOverlapMm=max(depths, default=""),
                tableIgnoredSteps=ignored if depths else "")


def credit_conflicts(rows, records):
    """Track conflicts once per credited replay record, even across multiple ticks."""
    skin, table, binding, incomplete, ignored = (set() for _ in range(5))
    first = ""
    for row in rows:
        index = int(row["record"])
        if not records[index-1]["manipulation_counted"]:
            continue
        gap = row["faceGapMm"] or row["vertexGapMm"]
        if float(gap) < 0 or row.get("cylinderFaceInside") == "True":
            skin.add(index)
        if row["bound"] != "True" or row["active"] != row["requested"] or not int(row["active"]):
            binding.add(index)
        if not row.get("tableOverlapMm"):
            incomplete.add(index)
        elif float(row["tableOverlapMm"]) > 0:
            table.add(index)
        if row.get("tablePairIgnored") == "True":
            ignored.add(index)
        if not first and (skin or table or binding):
            first = row["step"]
    return dict(creditedWithOverlap=len(skin | table), creditedWithSkinOverlap=len(skin),
                creditedWithTableOverlap=len(table), creditedWithoutFullSupport=len(binding),
                creditedMissingTableEvidence=len(incomplete), creditedIgnoringTable=len(ignored),
                firstConflictStep=first, conflictingCredits=len(skin | table | binding))


def cylinder_faces(rows):
    flags = [r.get("cylinderFaceInside", "") for r in rows]
    if any(flag not in ("", "True", "False") for flag in flags):
        raise ValueError("Invalid cylinder face sample")
    measured = sum(bool(f) for f in flags)
    return dict(cylinderFaceSamples=measured,
                cylinderFaceInsideSteps=flags.count("True") if measured else "",
                cylinderFaceOnlySteps=sum(flag == "True" and float(row["vertexGapMm"]) >= 0
                                          for row, flag in zip(rows, flags)) if measured else "")


def summarize(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f))
    if not rows or not rows[-1]["phase"].endswith("release") and not rows[-1]["terminal"]:
        raise ValueError("Missing samples")
    scenario = path.name.split(".")[0]
    trace = path.with_name(scenario + ".ndjson")
    with trace.open(encoding="utf-8-sig") as source:
        records = [json.loads(line) for line in source]
    if not records or int(rows[-1]["record"]) != len(records) or int(rows[0]["step"]) != 1:
        raise ValueError(f"{scenario}: truncated step or replay stream")
    measured = motion(records, scenario)
    shape = "faceGapMm" if rows[0]["faceGapMm"] else "vertexGapMm"
    values = []
    switches = breaks = support_loss = detached = 0
    previous = None
    event_steps = {"loss": [], "detach": [], "switch": [], "break": []}
    switching_jump = 0.
    idx = 0
    owner_lag = []
    missing_pads = []
    for row in rows:
        idx = check_snapshot(row, records, idx)
        if row["owned"] != row["bound"]:
            owner_lag.append(row["step"])
        if row["owned"] == "True" and row["active"] != row["requested"]:
            missing_pads.append(row["step"])
        gap = float(row[shape])
        if not all(math.isfinite(float(row[k])) for k in (shape, "deltaMm", "angleDeg", "time")):
            raise ValueError("Nonfinite measurement")
        values.append(gap)
        if previous:
            if (int(row["step"]) != int(previous["step"]) + 1 or
                    float(row["time"]) <= float(previous["time"])):
                raise ValueError("Missing or reordered physics step")
            if (row["requested"] != previous["requested"] and
                    min(int(row["requested"]), int(previous["requested"])) > 0 and
                    previous["owned"] == "True"):
                switches += 1
                event_steps["switch"].append(row["step"])
                switching_jump = max(switching_jump, float(row["deltaMm"]))
                if row["continuous"] != "True":
                    event_steps["break"].append(row["step"])
                breaks += row["continuous"] != "True"
        if row["supportLost"] == "True":
            event_steps["loss"].append(row["step"])
        if row["detachAboveTable"] == "True":
            event_steps["detach"].append(row["step"] + "/" + row["phase"] + "/" + row["terminal"])
        previous = row
        support_loss += row["supportLost"] == "True"
        detached += row["detachAboveTable"] == "True"
    def peak(key):
        row = max(rows, key=lambda r:float(r[key]))
        return round(float(row[key]), 5), int(row["step"])
    distance, at = peak("deltaMm")
    angle, turn = peak("angleDeg")
    return dict(scenario=scenario, samples=len(rows), method=shape, **measured, **vertex_regions(rows), **table_contact(rows),
                **credit_conflicts(rows, records), **cylinder_faces(rows),
                inside=sum(v<0 for v in values), peakMm=round(max(0.,-min(values)),6),
                deepestStep=rows[values.index(min(values))]["step"] if min(values)<0 else "",
                jumpMm=distance, jumpStep=at, angleDeg=angle, turnStep=turn,
                supportLoss=support_loss, ownerBindingMismatch=len(owner_lag), detachAbovePlane=detached,
                firstOwnerMismatch=owner_lag[0] if owner_lag else "",
                firstMaskMismatch=missing_pads[0] if missing_pads else "",
                requestedChanges=switches, discontinuous=breaks,
                minGapMm=min(values), worstSwitchMm=round(switching_jump, 6) if switches else "",
                **{key+"Steps":"|".join(steps) for key,steps in event_steps.items()},
                maskChanges=sum(r["maskChange"]=="True" for r in rows),
                mismatchedWhileOwned=len(missing_pads))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    parser.add_argument("--only", nargs="+", help="Explicit targeted replays, separate output")
    args = parser.parse_args()
    folder = args.folder
    files = sorted(folder.glob("*.steps.csv"))
    if args.only:
        if any(not name.isalnum() for name in args.only) or len(set(args.only)) != len(args.only):
            parser.error("Invalid or repeated scenario name")
        files = [folder/(name+".steps.csv") for name in args.only]
    elif len(files) != 14:
        raise SystemExit(f"Expected 14 complete scenarios, got {len(files)}")
    data = [summarize(f) for f in files]
    with (folder/("targeted.csv" if args.only else "continuity.csv")).open("x",newline="",encoding="utf-8") as output:
        writer = csv.DictWriter(output,fieldnames=list(data[0]))
        writer.writeheader()
        writer.writerows(data)
    print(len(data),"scenarios",sum(r["samples"] for r in data),"samples")
