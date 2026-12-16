"""Build a local M2 review page from independent scores and audited Unity traces."""
import argparse
import csv
from collections import defaultdict
import json
import math
from pathlib import Path


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def table(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def project(session, last):
    """Project 20 normalized controls onto the native open-to-fist axis."""
    a, b = session["open20"], session["fist20"]
    if len(a) != 20 or len(b) != 20 or len(last) != 20:
        raise ValueError("Invalid control count")
    axis = [y-x for x,y in zip(a,b)]
    return sum((v-x)*d for v,x,d in zip(last,a,axis))/sum(d*d for d in axis)


def payload(root):
    report = root/"ME"/"report"
    metrics = read(report/"metrics.json")
    alternate = read(report/"sensitivity.json")
    def key(row):
        return int(row["run"].lstrip("R")), int(row["seq"]), row["trial_id"], float(row["time_s"])

    alt = {key(r): r["variable_only"] for r in table(report/"sensitivity.csv")}
    frames, audits = {}, []
    for run in ("R09", "R10"):
        directory = root/"Unity"/("ME-"+run)
        audit = read(directory/"replay.json")
        session = read(directory/"session.json")
        source = metrics["sha256"][f"predictions/{run}.jsonl"]
        if not audit["complete"] or source != audit["sha256"] or source != session["sha256"]:
            raise ValueError(f"Replay is incomplete or mismatched for {run}")
        audits.append(audit)
        for row in table(directory/"replay.csv"):
            if key(row) in frames or row["status"] != "applied":
                raise ValueError("Duplicate or missing Unity command")
            frames[key(row)] = (float(row["grip"]), project(session, json.loads(row["final20"])),
                                float(row["delay_s"])*1000)
    groups = defaultdict(list)
    for row in table(report/"pairs.csv"):
        k = key(row)
        request, pose, delay = frames.pop(k)
        if not math.isclose(request, float(row["display"]), abs_tol=1e-8):
            raise ValueError("Mismatched Unity request")
        groups[row["trial_id"]].append(dict(t=k[3], prediction=request, pose=pose, delay=delay,
            reference=float(row["grip_ref"]) if row["grip_ref"] else None,
            alternate=float(alt[k]) if alt[k] else None, template=float(row["template"])))
    if frames or not groups:
        raise ValueError("Unpaired data")
    return dict(metrics=metrics, alternate=alternate, trials=groups, audits=audits)


def build(root):
    data = json.dumps(payload(root), ensure_ascii=False, allow_nan=False).replace("<", r"\u003c")
    page = Path(__file__).with_name("grip_view.html").read_text(encoding="utf-8")
    (root/"index.html").write_text(page.replace("/*DATA*/null", data), encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True, help="Directory containing ME and Unity")
    build(parser.parse_args().root)
