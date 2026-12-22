"""Summarize MeshContinuitySurvey. Maxima locate jumps, never infer a passing grasp."""
import csv
import math
import sys
from pathlib import Path


def summarize(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f))
    if not rows or not rows[-1]["phase"].endswith("release") and not rows[-1]["terminal"]:
        raise ValueError("Missing samples")
    shape = "faceGapMm" if rows[0]["faceGapMm"] else "vertexGapMm"
    values = []
    switches = breaks = unbound = support_loss = detached = 0
    previous = None
    event_steps = {"loss": [], "detach": [], "switch": [], "break": []}
    switching_jump = 0.
    for row in rows:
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
        unbound += row["owned"] != row["bound"]
        support_loss += row["supportLost"] == "True"
        detached += row["detachAboveTable"] == "True"
    def peak(key):
        row = max(rows, key=lambda r:float(r[key]))
        return round(float(row[key]), 5), int(row["step"])
    distance, at = peak("deltaMm")
    angle, turn = peak("angleDeg")
    return dict(scenario=path.name.split(".")[0], samples=len(rows), method=shape,
                inside=sum(v<0 for v in values), peakMm=round(max(0.,-min(values)),6),
                deepestStep=rows[values.index(min(values))]["step"] if min(values)<0 else "",
                jumpMm=distance, jumpStep=at, angleDeg=angle, turnStep=turn,
                supportLoss=support_loss, ownerBindingMismatch=unbound, detachAbovePlane=detached,
                requestedChanges=switches, discontinuous=breaks,
                minGapMm=min(values), worstSwitchMm=round(switching_jump, 6) if switches else "",
                **{key+"Steps":"|".join(steps) for key,steps in event_steps.items()},
                maskChanges=sum(r["maskChange"]=="True" for r in rows),
                mismatchedWhileOwned=sum(r["owned"]=="True" and r["active"]!=r["requested"] for r in rows))


if __name__ == "__main__":
    folder = Path(sys.argv[1])
    data = [summarize(f) for f in sorted(folder.glob("*.steps.csv"))]
    if len(data) != 14:
        raise SystemExit(f"Expected 14 complete scenarios, got {len(data)}")
    with (folder/"continuity.csv").open("x",newline="",encoding="utf-8") as output:
        writer = csv.DictWriter(output,fieldnames=list(data[0]))
        writer.writeheader()
        writer.writerows(data)
    print(len(data),"scenarios",sum(r["samples"] for r in data),"samples")
