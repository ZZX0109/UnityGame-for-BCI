"""Read exported Unity motion JSONL and an optional, independently prepared load file."""
import hashlib
import json
from collections import Counter
from math import radians
from pathlib import Path

from elbow import angle, balance, number

BODY = "pelvis_bodySpace(+Y-up,+X-wearer-right,+Z-forward)"
PLANE = "elbow-forward-up"
MAX_DT = 0.1
MAX_SPEED = 0.05
MAX_ACCEL = 0.5
MAX_SHOULDER = radians(1)


def records(path):
    with Path(path).open(encoding="utf-8-sig") as stream:
        for n, line in enumerate(stream, 1):
            if not line.strip():
                continue
            obj = json.loads(line)
            if not isinstance(obj, dict):
                raise ValueError(f"line {n} must be a JSON object")
            yield obj


def checksum(path):
    h = hashlib.sha256()
    with Path(path).open("rb") as stream:
        for block in iter(lambda: stream.read(65536), b""):
            h.update(block)
    return h.hexdigest()


def integer(row, key):
    value = row[key]
    if type(value) is not int or value < 0:
        raise ValueError(f"invalid {key}")
    return value


def key(row):
    stamp = number(row["timestampS"], "timestampS")
    side = integer(row, "side")
    if side not in (1, 2) or stamp < 0:
        raise ValueError("bad side or timestamp")
    return side, integer(row, "epoch"), integer(row, "revision"), stamp


def read_modalities(item):
    # Retain optional synchronized metadata, never substitute EMG for torque or zero.
    channels = {}
    for name in ("emg", "eeg", "glove", "reference"):
        data = item.get(name)
        if data is None:
            continue
        if (not isinstance(data, dict) or key(data) != key(item)
                or data.get("clock") != "unity.timestampS"
                or data.get("quality") != "ok" or not data.get("instrument")):
            raise ValueError(f"unaligned or invalid {name}")
        if name == "emg":
            if not data.get("electrode_site"):
                raise ValueError("missing electrode site")
            for field in ("flexor_rms_uv", "extensor_rms_uv"):
                if number(data[field], field) < 0:
                    raise ValueError("negative EMG RMS")
        if name == "reference":
            number(data["torque_nm"], "reference")
            if data["instrument"] == item.get("force_instrument") or data.get("independent") is not True:
                raise ValueError("reference needs a separate independent instrument")
        channels[name] = data
    return channels


def load_index(path, motion_sha):
    out = {}
    if path is None:
        return out
    for item in records(path):
        if (item.get("schema") != "elbow-loads/1" or item.get("motion_sha256") != motion_sha
                or item.get("frame") != PLANE or item.get("clock") != "unity.timestampS"
                or item.get("origin") not in ("synthetic", "assumed", "sensor")
                or not item.get("force_instrument")):
            raise ValueError("wrong source trace, frame, units, origin or clock")
        k = key(item)
        if k in out:
            raise ValueError("duplicate load key")
        out[k] = (item, read_modalities(item))
    return out


def angles(row):
    schema = integer(row, "schemaVersion")
    if (schema not in (4, 5, 6) or row["bodyFrame"] != BODY or row["positionUnit"] != "m"
            or integer(row, "elbowFlexionConventionVersion") != 1):
        raise ValueError("unsupported frame, schema, position unit or elbow zero")
    if schema == 4:
        if row["angleUnit"] != "deg":
            raise ValueError("schema 4 requires deg")
        a = row["finalOutputAngles"]
        def get(field):
            return radians(number(a[field + "Deg"], field))
    else:
        if row["angleUnit"] != "rad" or row["canonicalAngleUnit"] != "rad":
            raise ValueError("schema 5/6 requires rad")
        a = row["finalOutputAnglesRad"]
        def get(field):
            return number(a[field + "Rad"], field)
    return angle(get("elbowFlexion")), max(abs(get(f)) for f in
                                          ("shoulderFlexion", "shoulderAbduction", "shoulderRotation"))


def analyze(path, loads_path, arm):
    raw = Path(path)
    if raw.name.endswith(".partial"):
        raise ValueError("use a finalized trace")
    digest = checksum(raw)
    loads = load_index(loads_path, digest)
    return analyze_rows(records(raw), digest, loads, arm)


def analyze_rows(stream, digest, loads, arm):
    """Allow a read-only archive stream; use the same checks as a local trace."""
    loads = dict(loads)
    rows, prev = [], {}
    for row in stream:
        if row.get("recordType") != "upper_limb_motion_frame":
            continue  # Events and sanitized input receipts are not output poses.
        k = key(row)
        side, epoch, revision, stamp = k
        q, shoulder = angles(row)
        speed = abs(number(row["jointVelocityRadS"]["elbowFlexionRad"], "speed"))
        accel = abs(number(row["jointAccelerationRadS2"]["elbowFlexionRad"], "acceleration"))
        old = prev.get(side)
        reason = []
        if old:
            old_epoch, old_rev, old_time, old_q, old_source = old
            dt = stamp - old_time
            if old_epoch != epoch or old_source != row["sourceId"]:
                reason.append("segment_boundary")
            elif dt <= 0 or revision <= old_rev:
                raise ValueError("non-monotonic motion stream")
            elif dt > MAX_DT + 1e-9:
                reason.append("time_gap")
            elif abs(q - old_q) / dt > MAX_SPEED:
                reason.append("moving")
        else:
            reason.append("segment_start")
        prev[side] = epoch, revision, stamp, q, row["sourceId"]
        if row["isValid"] is not True or row["hasPose"] is not True:
            reason.append("invalid_pose")
        if integer(row, "inputFrameStatus") not in (0, 1):
            reason.append("stale")
        if shoulder > MAX_SHOULDER:
            reason.append("shoulder_out_of_plane")
        if speed > MAX_SPEED or accel > MAX_ACCEL:
            reason.append("dynamic")
        item, channels = loads.pop(k, ({}, {}))
        if item.get("forces") is None:
            reason.append("unknown_load")
        else:
            demand = arm.demand(q, item["forces"])
        if type(row["hasAssistance"]) is not bool:
            raise ValueError("ambiguous assistance flag")
        result = dict(side=side, epoch=epoch, revision=revision, timestamp_s=stamp,
                      elbow_rad=q, wrist_xy_m=arm.fk(q), source=row["sourceId"],
                      provenance=row["provenance"], assisted=row["hasAssistance"],
                      load_origin=item.get("origin"), forces=item.get("forces"),
                      force_instrument=item.get("force_instrument"),
                      channels=channels, excluded=reason, required_nm=None,
                      allocation=None)
        if not reason:
            result.update(demand, allocation=balance(q, demand["required_nm"]))
        rows.append(result)
    if not rows:
        raise ValueError("no upper_limb_motion_frame records")
    if loads:
        raise ValueError("unmatched force sample (side/epoch/revision/time)")
    return dict(motion_sha256=digest, rows=rows,
                exclusions=dict(Counter(reason for row in rows for reason in row["excluded"])))
