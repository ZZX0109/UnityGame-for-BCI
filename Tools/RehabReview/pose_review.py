"""Check bilateral wrist and thumb evidence against a predeclared, independent reference."""
import argparse
import json
from math import dist
from pathlib import Path
from protocol import scalar, token, SIDES
from review import read, require

AXES = ("flex", "deviation", "rotation")
FINGERS = ("index","middle","ring","little")
CASES = ("normal","zero","below")


def vec(v):
    require(isinstance(v,list) and len(v)==3)
    return [scalar(x,-3000,3000) for x in v]


def audit(doc):
    require(doc["schema"]=="pose-check/1" and doc["source"] in ("synthetic","saved-scene"))
    token(doc["build"])
    angle_tol = scalar(doc["angleToleranceDeg"],0,180)
    tip_tol = scalar(doc["tipToleranceMm"],0,1000)
    seen, findings = set(), []
    writer = token(doc["writer"])
    for row in doc["samples"]:
        side,kind,case = row["side"],row["task"],row["case"]
        key = side,kind,case
        require(side in SIDES and kind in AXES+FINGERS and case in CASES and key not in seen)
        seen.add(key)
        require(type(row["step"]) is int and row["step"]>=0)
        issues = []
        if row["writers"] != [writer]:
            issues.append("writer")
        if kind in AXES:
            measured = scalar(row["boneDeg"],-360,360)
            error = abs(measured-scalar(row["referenceDeg"],-360,360))
            if error > angle_tol:
                issues.append("angle")
            if case=="zero" and abs(measured)>angle_tol:
                issues.append("zero_drift")
        else:
            measured = dist(vec(row["thumbMm"]),vec(row["fingerMm"]))
            error = abs(measured-scalar(row["referenceMm"],0,1000))
            if error > tip_tol:
                issues.append("distance")
        for k in ("expectedPrompt","observedPrompt","scoreIncrement"):
            require(type(row[k]) is bool)
        if row["expectedPrompt"] != row["observedPrompt"]:
            issues.append("prompt")
        if row["scoreIncrement"] != (case=="normal"):
            issues.append("score")
        findings.append(dict(side=side,task=kind,case=case,step=row["step"],measured=measured,error=error,issues=issues))
    missing = [[s,k,c] for s in SIDES for k in AXES+FINGERS for c in CASES if (s,k,c) not in seen]
    return dict(build=doc["build"],source=doc["source"],rows=findings,missing=missing,
                consistent=not missing and all(not f["issues"] for f in findings), fieldAccepted=False)


def example():
    rows=[]
    for s in SIDES:
        for k in AXES+FINGERS:
            for c in CASES:
                hit=c=="normal"
                row=dict(step=len(rows)+1,side=s,task=k,case=c,writers=["Rig"],expectedPrompt=hit,
                         observedPrompt=hit,scoreIncrement=hit)
                if k in AXES:
                    deg={"normal":20,"zero":0,"below":3}[c]
                    row.update(boneDeg=deg,referenceDeg=deg)
                else:
                    gap={"normal":3,"zero":80,"below":15}[c]
                    row.update(thumbMm=[0,0,0],fingerMm=[0,gap,0],referenceMm=gap)
                rows.append(row)
    return dict(schema="pose-check/1",source="synthetic",build="demo",writer="Rig",
                angleToleranceDeg=.5,tipToleranceMm=1,samples=rows)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input",type=Path,help="Omit to print the synthetic template")
    args=parser.parse_args()
    print(json.dumps(audit(read(args.input)) if args.input else example(),indent=2,allow_nan=False))
