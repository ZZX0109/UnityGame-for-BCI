"""Produce small synthetic inputs for the same formal review commands."""

import argparse
import json
from math import radians, sin
from pathlib import Path

from elbow import Arm, scenario
from motion import BODY, PLANE, checksum
from synthetic_study import session
from validation import digest, example, verify_plan, review


def encode(doc):
    return json.dumps(doc, allow_nan=False, sort_keys=True, separators=(",", ":"))


def add_file(folder, name, content):
    path = folder / name
    with path.open("x", encoding="utf-8", newline="\n") as f:
        f.write(content)
    return dict(file=name, sha256=checksum(path))


def elbow_record(folder, e, i, plan):
    q = radians(35 + 10 * (i % 7))
    arm = Arm(**plan["arm"])
    motion, loads = [], []
    for n in range(plan["min_frames"] + 1):
        tag = dict(timestampS=n * 0.02, side=e["side"], epoch=1, revision=n + 1)
        rest = dict(
            elbowFlexionRad=q, shoulderFlexionRad=0, shoulderAbductionRad=0, shoulderRotationRad=0
        )
        motion.append(
            dict(
                tag,
                recordType="upper_limb_motion_frame",
                schemaVersion=5,
                bodyFrame=BODY,
                positionUnit="m",
                angleUnit="rad",
                canonicalAngleUnit="rad",
                elbowFlexionConventionVersion=1,
                finalOutputAnglesRad=rest,
                jointVelocityRadS=dict(elbowFlexionRad=0),
                jointAccelerationRadS2=dict(elbowFlexionRad=0),
                provenance=2,
                sourceId="unity",
                hasAssistance=False,
                isValid=True,
                hasPose=True,
                inputFrameStatus=1,
                synthetic_run=i,
            )
        )
        sync = dict(tag, clock="unity.timestampS", quality="ok")
        mass = e["payload_kg"]
        loads.append(
            dict(
                tag,
                schema="elbow-loads/1",
                subject=e["subject"],
                batch=e["batch"],
                day=e["day"],
                session=e["session"],
                clock="unity.timestampS",
                origin="synthetic",
                frame=PLANE,
                forces=scenario(arm, q, mass, 0, 0)[:1],
                force_instrument="force",
                emg=dict(
                    sync,
                    instrument="emg",
                    electrode_site="elbow-pair",
                    flexor_rms_uv=30 + 20 * mass,
                    extensor_rms_uv=6,
                ),
                # Deliberately synthetic labels. Not evidence of independent measurement.
                reference=dict(
                    sync,
                    instrument="dynamometer",
                    independent=True,
                    torque_nm=sin(q) * (2.5 + 3.4 * mass) + 0.05 * (i % 2),
                ),
            )
        )
    e["motion"] = add_file(folder, f"motion-{i}.ndjson", "".join(encode(v) + "\n" for v in motion))
    e["loads"] = add_file(
        folder,
        f"loads-{i}.ndjson",
        "".join(encode(dict(v, motion_sha256=e["motion"]["sha256"])) + "\n" for v in loads),
    )
    e["uncertainty"] = dict(reference_error_nm=0.015, force_error_n=0.05, point_error_m=0.001)


def create(folder, task):
    plan = example(task)
    pin = verify_plan(plan)
    folder.mkdir(parents=True)
    add_file(folder, "plan.json", json.dumps(plan, indent=2))
    ledger = dict(schema="upper-limb-ledger/1", origin="synthetic", protocol_pin=pin, records=[])
    for subject in plan["subjects"]:
        for split in ("train", "test"):
            for part in plan[split + "_kg"] if task == "elbow" else plan["conditions"]:
                i = len(ledger["records"])
                e = dict(
                    subject=subject,
                    split=split,
                    side=plan["side"],
                    batch=plan["batch"],
                    assisted=False,
                    day=plan[split + "_day"],
                    session=f"bench-{i}",
                )
                if task == "elbow":
                    e["payload_kg"] = part
                    elbow_record(folder, e, i, plan)
                else:
                    seed = (
                        301
                        + 4 * plan["subjects"].index(subject)
                        + 2 * plan["conditions"].index(part)
                        + (split == "test")
                    )
                    record = session(subject, part, split, seed)
                    e.update(condition=part, session=record["session"])
                    record.update(
                        features=plan["features"],
                        labels="independent_cues",
                        batch=plan["batch"],
                        assisted=False,
                    )
                    for name, stream in record["streams"].items():
                        stream.update(
                            role="observed_feature",
                            origin="synthetic",
                            instrument="fixture-" + name,
                            subject=subject,
                            day=e["day"],
                            batch=plan["batch"],
                            condition=part,
                        )
                    e["file_ref"] = add_file(folder, f"cup-{i}.json", encode(record))
                ledger["records"].append(e)
    add_file(folder, "ledger.json", json.dumps(ledger, indent=2))
    return plan, ledger


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    args.out.mkdir(parents=True)
    for task in ("elbow", "cup"):
        folder = args.out / task
        plan, ledger = create(folder, task)
        p, ledger_pin = verify_plan(plan), digest(ledger)
        report = review(plan, ledger, folder, p, ledger_pin)
        add_file(folder, "report.json", json.dumps(report, indent=2, allow_nan=False))
        print(task, "--plan-pin", p, "--ledger-pin", ledger_pin)


if __name__ == "__main__":
    main()
