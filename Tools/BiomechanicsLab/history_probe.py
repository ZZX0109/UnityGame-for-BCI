"""Aggregate, read-only checks of the published Unity fixtures and replay outputs.

Run inside UnityGame-for-BCI after fetching the tagged commits. No extraction,
file writes, participant-level output, or inference across independent sessions.
"""

import csv
import gzip
import hashlib
import json
import subprocess
from collections import Counter
from math import dist, radians
import numpy as np

from arm_chain import CHANNELS, Profile, pose
from elbow import Arm
from motion import analyze_rows

R4 = "ed1fd65b1451f38ba67cbdca54d1a958de9aea64"
ARM_FILES = (
    "evidence/B6/game04-upper-limb-entry-r1/upperlimb-bilateral-motion-v4.ndjson.gz",
    "evidence/B7/shared-runtime-r1/game04-traces/upper-limb-v5-20261207T185146000Z-e26d58f7718e4abd8de6539d23c66a7c.ndjson",
)
EEG_COMMITS = (
    "62e9d49877e3ca724eeeb7b09bd7d084a04237b3",
    "aa6f04bca390c73a216f90c03943eb7e79279dc2",
    "9c9fd1dfb487fb735aab58391d3e8743be46f624",
    R4,
)
EEG_PATH = "Assets/StreamingAssets/Replays/eeg/eeg_{}_all.jsonl"
EYE = "d5572b040a53f6d5877c1ba3de3bef95ad294543"
EYE_PATH = "Tools/EyeTracking/Evidence-1215/filter-comparison.csv"


def read(commit, path):
    return subprocess.check_output(["git", "show", commit + ":" + path])


def rig_rotation(quaternion):
    x, y, z, w = (quaternion[k] for k in "xyzw")
    if abs(x * x + y * y + z * z + w * w - 1.0) > 1e-5:
        raise ValueError("invalid rig quaternion")
    k = np.array([[0.0, -z, y], [z, 0.0, -x], [-y, x, 0.0]])
    return np.eye(3) + 2 * w * k + 2 * k @ k


def arm_summary(blob):
    """Archived v4/v5 internal FK geometry. No fabricated support forces."""
    stats, residuals = Counter(), []
    initial, rig_errors = {}, []

    def stream():
        for line in blob.splitlines():
            row = json.loads(line)
            if row.get("recordType") == "upper_limb_motion_frame":
                stats[f"v{row['schemaVersion']}.side{row['side']}"] += 1
                if row["provenance"] != 2:
                    raise ValueError("expected the published simulation")
                if row["hasKinematicReferencePose"]:
                    arm = Profile(
                        lengths_m=[
                            row["calibratedUpperArmLengthM"],
                            row["calibratedForearmLengthM"],
                            0.16,
                        ]
                    )
                    q = (
                        [radians(row["finalOutputAngles"][k + "Deg"]) for k in CHANNELS]
                        if row["schemaVersion"] == 4
                        else [row["finalOutputAnglesRad"][k + "Rad"] for k in CHANNELS]
                    )
                    shoulder = row["kinematicShoulderPositionBodyM"]
                    wrist = row["kinematicWristPositionBodyM"]
                    position = [wrist[k] - shoulder[k] for k in ("z", "y", "x")]
                    residuals.append(dist(position, pose(arm, row["side"], q)[0][2]))
                    # Independent replay check of the saved rig conventions only.
                    # Calibrate segment vectors once, then use rotations alone.
                    base = np.array([shoulder[k] for k in "xyz"])
                    end = np.array([wrist[k] for k in "xyz"])
                    ru = rig_rotation(row["kinematicUpperArmRotationBody"])
                    rf = rig_rotation(row["kinematicForearmRotationBody"])
                    if row["side"] not in initial:
                        elbow = np.array([row["kinematicElbowPositionBodyM"][k] for k in "xyz"])
                        initial[row["side"]] = ru.T @ (elbow - base), rf.T @ (end - elbow)
                    else:
                        upper, forearm = initial[row["side"]]
                        rig_errors.append(dist(base + ru @ upper + rf @ forearm, end))
            yield row

    result = analyze_rows(stream(), hashlib.sha256(blob).hexdigest(), {}, Arm())
    return dict(
        frames=len(result["rows"]),
        by_schema_side=dict(stats),
        exclusions=result["exclusions"],
        eligible_with_load=sum(r["required_nm"] is not None for r in result["rows"]),
        fk_frames=len(residuals),
        max_lab_axis_wrist_error_m=max(residuals, default=None),
        heldout_rig_frames=len(rig_errors),
        max_rotated_segment_error_m=max(rig_errors, default=None),
    )


def m0_table(blob, role):
    rows = {}
    for line in blob.splitlines():
        r = json.loads(line)
        key = tuple(r[k] for k in ("subject", "run", "time", "duration"))
        if key in rows or r["source"] != role or r["intent"] not in ("rest", "left", "right", "both"):
            raise ValueError("duplicate or mismatched M0 output")
        rows[key] = r["intent"]
    return rows


def run():
    arms = {}
    for path in ARM_FILES:
        blob = read(R4, path)
        arms[path] = arm_summary(gzip.decompress(blob) if path.endswith(".gz") else blob)
    tables = {}
    for name, source in [("predictions", "prediction"), ("truth", "labels")]:
        path = EEG_PATH.format(name)
        versions = {
            subprocess.check_output(["git", "rev-parse", commit + ":" + path]).strip()
            for commit in EEG_COMMITS
        }
        if len(versions) != 1:
            raise ValueError("historical replays differ; review separately")
        tables[name] = m0_table(read(EEG_COMMITS[0], path), source)
    pred, truth = tables.values()
    if not truth or pred.keys() != truth.keys():
        raise ValueError("M0 trial identifiers do not match")
    eye = list(csv.DictReader(read(EYE, EYE_PATH).decode("utf-8-sig").splitlines()))
    return dict(
        unity=arms,
        eeg_m0=dict(
            copies=len(EEG_COMMITS),
            distinct_pairs=len(truth),
            same_label=sum(pred[k] == v for k, v in truth.items()),
        ),
        gaze_rows_by_source=dict(Counter(r["source"] for r in eye)),
        b13_gain=None,
        b20_gain=None,
        blocked=["no_independent_elbow_reference", "no_same_side_emg_and_load", "no_joint_cup_session"],
    )


if __name__ == "__main__":
    print(json.dumps(run(), indent=2, allow_nan=False))
