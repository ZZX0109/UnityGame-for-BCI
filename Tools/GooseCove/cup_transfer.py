"""Local, descriptive pre/post comparison of two independent W02 Cup windows."""
import argparse
import hashlib
import json
import math
from pathlib import Path
import re

from report import report

MATCH = ("protocol", "build", "setup", "calibration", "side", "source", "physics_dt_s")


def evidence(root, trial):
    path = (root / trial["file"]).resolve()
    if not path.is_relative_to(root.resolve()):
        raise ValueError("Evidence must be inside the manifest directory")
    raw = path.read_bytes()
    if hashlib.sha256(raw).hexdigest() != trial["sha256"]:
        raise ValueError("Evidence digest mismatch")
    return raw.decode("utf-8-sig").splitlines()


def window(settings):
    first, last = settings["first_step"], settings["last_step"]
    if (type(first) is not int or type(last) is not int or first < 1 or last <= first or
            last - first > 100000):
        raise ValueError("Choose a complete positive step window")
    return first, last


def number(value):
    return type(value) in (float, int) and math.isfinite(value)


def evaluate(lines, trial):
    first, last = window(trial)
    side = 0 if trial["side"] == "Left" else 1
    dt = trial["physics_dt_s"]
    motions, tracking = {}, {}

    def unknown(reason):
        return {"outcome": "unassessable", "reason": reason}

    for raw in lines:
        row = json.loads(raw)
        step = row.get("step")
        if type(step) is not int or not first <= step <= last:
            continue
        schema = row.get("schema")
        if schema == "cup-motion/1":
            if step != first + len(motions) or row.get("source") != trial["source"]:
                return unknown("sequence_or_source")
            motions[step] = row
        elif schema == "bare-check/2" and row.get("phase") == "FixedUpdate" and row.get("side") == trial["side"]:
            if step in tracking or row.get("source") != "XRHands" or row.get("objectId") != 601:
                return unknown("tracking_mapping")
            tracking[step] = row
    if len(motions) != last - first + 1:
        return unknown("incomplete_window")
    if motions[first].get("owner") != -1:
        return unknown("not_free_at_start")
    observed = {}
    previous_sample = epoch = None
    for step, row in motions.items():
        if step in tracking:
            t = tracking[step]
            age, stamp = t.get("t"), t.get("sampleTime")
            if (t.get("valid") is not True or not number(age) or not number(stamp) or
                    not 0 <= age - stamp < .15 or type(t.get("epoch")) is not int or
                    (epoch is not None and (epoch != t["epoch"] or stamp <= previous_sample))):
                return unknown("invalid_tracking")
            epoch = t["epoch"]
            previous_sample = stamp
            tracked_until = step + (.15 - (age - stamp)) / dt
        if previous_sample is None or step >= tracked_until:
            return unknown("missing_tracking")
        owner, lift, travel = (row.get(k) for k in ("owner", "lift", "travel"))
        if (type(owner) is not int or owner not in (-1, 0, 1) or not number(lift) or
                not number(travel) or travel < 0):
            return unknown("invalid_motion")
        if owner >= 0:
            mask = row.get(trial["side"].lower())
            if owner != side or type(mask) is not int or not 0 <= mask <= 31 or mask & 3 != 3:
                return unknown("owner_or_support")
        expected = ("free" if owner < 0 else "held" if lift < .01 else
                    "lifted" if travel < .05 else "transported")
        if row.get("state") != expected:
            return unknown("state_mismatch")
        if owner >= 0:
            observed.setdefault("hold", (step - first) * dt)
            if lift >= .01:
                observed.setdefault("lift", (step - first) * dt)
            if expected == "transported":
                observed.setdefault("transport", (step - first) * dt)
    return {"outcome": "transported" if "transport" in observed else "not_transported",
            "first_s": {name: observed.get(name) for name in ("hold", "lift", "transport")}}


def compare(doc, root):
    if doc.get("schema") != "goose-cup-pair/1":
        raise ValueError("Unexpected manifest")
    a, b, training = doc["before"], doc["after"], doc["training"]
    if any(a[k] != b[k] for k in MATCH):
        raise ValueError("Mismatched Cup task settings")
    for key in ("protocol", "setup", "calibration"):
        if not isinstance(a[key], str) or not a[key].strip():
            raise ValueError("Missing test condition")
    if (not re.fullmatch("[0-9a-f]{40}", a["build"]) or a["source"] != "XRHands/inferred" or
            a["side"] not in ("Left", "Right") or not number(a["physics_dt_s"]) or
            not 0 < a["physics_dt_s"] <= .05):
        raise ValueError("Invalid build, source, side or step")
    if any(t.get(k) is not False for t in (a, b) for k in ("prompted", "assisted")):
        raise ValueError("Both cup trials must be explicitly unprompted and unassisted")
    a0, a1 = window(a)
    b0, b1 = window(b)
    if a1 - a0 != b1 - b0 or (a["sha256"] == b["sha256"] and b0 <= a1):
        raise ValueError("Use equal, non-overlapping, ordered windows")
    sessions = [s for s in report(evidence(root, training)) if s["round"] == training["round"]]
    if (len(sessions) != 1 or sessions[0]["side"] != a["side"] or sessions[0]["source"] != "W02" or
            sessions[0]["outcome"] == "blocked" or sessions[0]["attempts"] == 0 or
            sessions[0]["purpose"] == "Assessment" or
            (sessions[0]["purpose"] == "Practice" and sessions[0]["outcome"] != "won")):
        raise ValueError("Verify the W02 game, hand and round mapping")
    before, after = (evaluate(evidence(root, t), t) for t in (a, b))
    delta = None
    if before["outcome"] == after["outcome"] == "transported":
        delta = after["first_s"]["transport"] - before["first_s"]["transport"]
    return {"schema": "goose-cup-comparison/1", "settings": {k: a[k] for k in MATCH},
            "mapping": {k: {key: value for key, value in doc[k].items()
                            if key in ("sha256", "first_step", "last_step", "round")}
                        for k in ("before", "training", "after")},
            "training": sessions[0], "before": before, "after": after,
            "transport_after_minus_before_s": delta}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    args = parser.parse_args()
    data = json.loads(args.manifest.read_text(encoding="utf-8-sig"))
    print(json.dumps(compare(data, args.manifest.parent), allow_nan=False, indent=2))
