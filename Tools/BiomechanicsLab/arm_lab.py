"""Reproducible offline arm7 experiments. Does not read or command hardware."""
import argparse
import json
from dataclasses import asdict
from pathlib import Path

import numpy as np

from arm_chain import CHANNELS, MODEL, Profile, load, local_axes, pose, solve_position, vector
from elbow import number
from lab import json_text
from motion import angles, checksum, integer, key, records
from muscle_drive import Calibration, Drive, TOLERANCE_NM, emg_drive

TRIAL = "arm7-trial/1"


def demo(side=2):
    """Synthetic reach, brief hold, and return. Analytic velocities and accelerations."""
    a = np.radians([5, 15, -10, 95, 0, 5, 0])
    move = np.radians([45, 23, 25, -58, 40, -22, 15])
    rows = []
    for i in range(201):
        t = i / 50
        u = min(t, 4 - t, 1.6) / 1.6
        h = u**3 * (10 - 15*u + 6*u*u)
        dh = (1 if t < 2 else -1) * 30*u**2*(1-u)**2 / 1.6
        ddh = 60*u*(1-u)*(1-2*u) / 1.6**2
        rows.append(dict(t_s=t, q_rad=(a + h*move).tolist(), dq_rad_s=(dh*move).tolist(),
                         ddq_rad_s2=(ddh*move).tolist(), support_n=3. + 4.*h))
    return dict(schema=TRIAL, origin="synthetic", side=side, payload_kg=.5, frames=rows)


def from_unity(doc, path, profile):
    """Bind a load-only trial to exactly one contiguous, fixed-base Unity stream."""
    if (path.name.endswith(".partial") or doc.get("motion_sha256") != checksum(path)
            or doc.get("clock") != "unity.timestampS"
            or doc.get("geometry") != "fixed-base-lab-axes"):
        raise ValueError("need finalized matching fixed-base Unity trace")
    frames = doc["frames"]
    index, prev, shoulder = 0, None, None
    for row in records(path):
        if row.get("recordType") != "upper_limb_motion_frame":
            continue
        side, epoch, revision, stamp = key(row)
        if side != doc["side"]:
            continue
        angles(row)  # cross-check field versions, units, elbow zero and body frame
        if (integer(row, "schemaVersion") not in (5, 6)
                or row.get("isValid") is not True or row.get("hasPose") is not True
                or integer(row, "inputFrameStatus") not in (0, 1)
                or type(row["hasAssistance"]) is not bool or integer(row, "trunkMode") != 0
                or row.get("hasKinematicReferencePose") is not True
                or row.get("hasWristPosePrediction") is not False):
            raise ValueError("invalid, stale or incompatible Unity pose")
        identity = (epoch, row["sourceId"], integer(row, "provenance"), row["hasAssistance"])
        if prev and (identity != prev[0] or revision <= prev[1]):
            raise ValueError("split trace at source, segment or assistance change")
        prev = identity, revision
        if index >= len(frames):
            raise ValueError("missing synchronized support")
        sample = frames[index]
        if (integer(sample, "epoch") != epoch or integer(sample, "revision") != revision
                or number(sample["t_s"], "t_s") != stamp):
            raise ValueError("mismatched load sample")
        for dest, src in (("q_rad", "finalOutputAnglesRad"), ("dq_rad_s", "jointVelocityRadS"),
                          ("ddq_rad_s2", "jointAccelerationRadS2")):
            values = row[src]
            if dest in sample or any(number(x, field) != 0 for field, x in values.items()
                                     if field.startswith("clavicle")):
                raise ValueError("ambiguous pose or moving base")
            sample[dest] = [values[name + "Rad"] for name in CHANNELS]
        # A tag alone cannot establish the axes, rest pose or segment lengths.
        # Compare against the FK reference, not the visually corrected wrist.
        def point(segment):
            p = row[f"kinematic{segment}PositionBodyM"]
            return vector([p[k] for k in ("z", "y", "x")], 3, segment)
        anchor = point("Shoulder")
        if shoulder is None:
            shoulder = anchor
        elif np.linalg.norm(anchor - shoulder) > .001:
            raise ValueError("shoulder moved relative to the body")
        joints = pose(profile, side, sample["q_rad"])[0]
        for j, name in ((1, "Elbow"), (2, "Wrist")):
            if np.linalg.norm(point(name) - anchor - joints[j]) > .001:
                raise ValueError("Unity reference pose differs from fixed-base model")
        index += 1
    if not index or index != len(frames):
        raise ValueError("unmatched trial samples")


def evaluate(doc, profile):
    if (doc["schema"] != TRIAL or doc["origin"] not in ("synthetic", "recording")
            or not isinstance(doc["frames"], list) or not doc["frames"]):
        raise ValueError("expected nonempty arm7 trial")
    side, payload = doc["side"], doc["payload_kg"]
    local_axes(side)
    calibration = Calibration(**doc["calibration"]) if "calibration" in doc else None
    drive = Drive(profile)
    rows, previous = [], None
    for frame in doc["frames"]:
        t = number(frame["t_s"], "t_s")
        if t < 0:
            raise ValueError("negative time")
        q, dq, ddq = [vector(frame[k], 7, k) for k in ("q_rad", "dq_rad_s", "ddq_rad_s2")]
        dt = t - previous if previous is not None else 0
        previous = t
        row, axes, origins = load(profile, side, q, dq, ddq, payload, frame["support_n"])
        emg, clipped = None, False
        if "emg" in frame or calibration:
            emg, clipped = emg_drive(frame.get("emg"), calibration, side, t)
        state = drive.evaluate(dt, q, dq, row["required_nm"], axes, origins, row["joints_m"],
                               emg, calibration.weight if calibration else 0.)
        row.update(t_s=t, q_rad=q.tolist(), dq_rad_s=dq.tolist(), ddq_rad_s2=ddq.tolist(),
                   emg_clipped=clipped, **state)
        rows.append(row)
    # Exercise the IK implementation on a known endpoint without reusing its angles.
    seed = np.radians([10., 10., 0., 60., 0., 0., 0.])
    target = rows[len(rows)//2]["joints_m"][-1]
    ik = solve_position(profile, side, target, seed)
    return dict(model=MODEL, origin=doc["origin"], mode="causal", side=side, channels=CHANNELS,
                parameters=asdict(profile), emg_weight=calibration.weight if calibration else None,
                ik=dict(target_m=target, seed_rad=seed.tolist(), **ik),
                balance_tolerance_nm=TOLERANCE_NM, rows=rows)


def residual_summary(rows):
    values = np.array([r["residual_nm"] for r in rows])
    return dict(frames=len(rows), balanced=sum(r["balanced"] for r in rows),
                max_abs_nm=float(np.max(np.abs(values))),
                rms_nm=float(np.sqrt(np.mean(values**2))))


def preview_demo(profile, side):
    """Known synthetic trajectory only. Never used with recordings or EMG."""
    result = evaluate(demo(side), profile)
    rows = result["rows"]
    baseline = residual_summary(rows)
    drive = Drive(profile)
    for i, row in enumerate(rows):
        _, _, axes, origins = pose(profile, side, row["q_rad"])
        dt = 0. if i == 0 else row["t_s"] - rows[i-1]["t_s"]
        row.update(drive.evaluate(dt, row["q_rad"], row["dq_rad_s"], row["required_nm"],
                                  axes, origins, row["joints_m"]))
        if i + 1 < len(rows):
            target = rows[i+1]
            u = drive.preview_excitation(target["t_s"] - row["t_s"], target["q_rad"],
                                         target["dq_rad_s"], target["required_nm"])
            for muscle, value in zip(row["muscles"], u):
                muscle["excitation"] = float(value)
    result.update(mode="preview", comparison=dict(causal=baseline, preview=residual_summary(rows)))
    return result


def save(folder, result, xml=None):
    template = Path(__file__).with_name("arm_view.html").read_text(encoding="utf-8")
    public = {k: result[k] for k in ("model", "origin", "mode", "side", "rows")}
    if result["mode"] == "preview":
        public["comparison"] = result["comparison"]
    inline = json_text(public).replace("<", "\\u003c")
    data = json_text(result)
    folder.mkdir(parents=True)
    (folder / "results.json").write_text(data, encoding="utf-8")
    (folder / "index.html").write_text(template.replace("__ARM_DATA__", inline), encoding="utf-8")
    if xml is not None:
        (folder / "arm7.xml").write_text(xml, encoding="utf-8")


def main(args=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="new output directory")
    parser.add_argument("--profile", type=Path, help="JSON Profile overrides")
    parser.add_argument("--trial", type=Path, help="aligned arm7-trial/1 JSON; default synthetic")
    parser.add_argument("--unity", type=Path, help="matching Unity NDJSON for load-only trial")
    parser.add_argument("--physics", action="store_true", help="cross-check rigid links in MuJoCo")
    parser.add_argument("--left", action="store_true", help="mirror generated demo only")
    parser.add_argument("--preview", action="store_true", help="one-step feedforward for demo only")
    opt = parser.parse_args(args)
    if opt.out.exists() or (opt.unity and not opt.trial) or ((opt.left or opt.preview) and opt.trial):
        parser.error("need new --out, --unity needs --trial, --left/--preview are demo only")
    try:
        def read(path):
            return json.loads(path.read_text(encoding="utf-8-sig"))
        profile = Profile(**read(opt.profile)) if opt.profile else Profile()
        side = 1 if opt.left else 2
        if opt.trial:
            doc = read(opt.trial)
            if opt.unity:
                from_unity(doc, opt.unity, profile)
            elif "motion_sha256" in doc:
                raise ValueError("supply matching --unity")
            result = evaluate(doc, profile)
            result["trial_sha256"] = checksum(opt.trial)
            if opt.unity:
                result["motion_sha256"] = doc["motion_sha256"]
        else:
            result = preview_demo(profile, side) if opt.preview else evaluate(demo(side), profile)
        xml = None
        if opt.physics:
            from arm_reference import check
            xml, result["reference"] = check(profile, result["side"], result["rows"])
        save(opt.out, result, xml)
    except (KeyError, TypeError, ValueError, ImportError, OSError, OverflowError,
            AttributeError, np.linalg.LinAlgError) as exc:
        parser.error(str(exc))
    n = sum(row["balanced"] for row in result["rows"])
    print(f"{n}/{len(result['rows'])} within model residual tolerance → {opt.out / 'index.html'}")


if __name__ == "__main__":
    main()
