"""Forward kinematics for fully specified CMU-style ASF/AMC rotations."""

import sys
import hashlib
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation
from body import MASKS, Solver, calibrate, errors, length
from trial import dump, revision

MAP = {"root": "pelvis", "lowerback": "spine", "thorax": "chest", "head": "head"}
for s in "lr":
    for bone, joint in zip(
        (
            "hipjoint",
            "femur",
            "tibia",
            "toes",
            "clavicle",
            "humerus",
            "wrist",
            "fingers",
        ),
        ("hip", "knee", "ankle", "toe", "shoulder", "elbow", "wrist", "hand"),
    ):
        MAP[s + bone] = s.upper() + joint


def rotation(order, angles, degrees):
    # ASF specifies rotations about fixed axes. Vectors are columns.
    r = np.eye(3)
    for axis, angle in zip(order.lower(), angles, strict=True):
        r = Rotation.from_euler(axis, angle, degrees=degrees).as_matrix() @ r
    return r


def metres(length_unit):
    unit = float(length_unit)
    if not np.isfinite(unit) or unit <= 0:
        raise ValueError("invalid file scale")
    return 0.0254 / unit


def parse(path):
    section = None
    units = {}
    root = {}
    parents = {}
    bones = {}
    for line in Path(path).read_text().splitlines():
        tokens = line.split()
        if not tokens or tokens[0].startswith("#"):
            continue
        key, *v = tokens
        if key.startswith(":"):
            section = key
            continue
        if section == ":units":
            units[key] = v[0]
        elif section == ":root":
            root[key] = v
        elif section == ":bonedata":
            if key == "begin":
                b = {}
            elif key == "end":
                bones[b["name"][0]] = b
            elif not key.startswith("("):
                b[key] = v
        elif section == ":hierarchy" and key not in ("begin", "end"):
            for child in v:
                if child in parents:
                    raise ValueError(child)
                parents[child] = key
    if set(parents) != set(bones) or units["angle"] not in ("deg", "rad"):
        raise ValueError("skeleton")
    factor = metres(units["length"])
    for b in bones.values():
        b["vector"] = np.array(b["direction"], float) * float(b["length"][0]) * factor
        b["basis"] = rotation(
            b["axis"][3], np.array(b["axis"][:3], float), units["angle"] == "deg"
        )
    root["basis"] = rotation(
        root["axis"][0], np.array(root["orientation"], float), units["angle"] == "deg"
    )
    return factor, root, bones, parents


def frames(asf, amc):
    factor, root, bones, parents = parse(asf)
    raw = []
    degrees = None
    for line in Path(amc).read_text().splitlines():
        if line.startswith(":DEGREES"):
            degrees = True
        if line.startswith(":RADIANS"):
            degrees = False
        if not line.strip() or line.startswith(("#", ":")):
            continue
        k, *v = line.split()
        if k.isdigit():
            if int(k) != len(raw) + 1:
                raise ValueError("frame")
            raw.append({})
        else:
            if not raw or k in raw[-1]:
                raise ValueError("duplicate channel")
            raw[-1][k] = list(map(float, v))
    if degrees is None or not raw:
        raise ValueError("angle units")

    def dynamic(k, order):
        if not order:
            return np.eye(3)
        data = np.array([r[k] for r in raw])
        if data.shape != (len(raw), len(order)) or not np.isfinite(data).all():
            raise ValueError(k)
        rot = np.eye(3)
        for i, key in enumerate(order):
            if key.lower().startswith("r"):
                rot = (
                    Rotation.from_euler(
                        key[-1].lower(), data[:, i : i + 1], degrees=degrees
                    ).as_matrix()
                    @ rot
                )
        return rot

    order = root["order"]
    R = {"root": root["basis"] @ dynamic("root", order)}
    p = {
        "root": factor
        * (
            np.array(root["position"], float)
            + np.array(
                [[r["root"][order.index(k)] for k in ("TX", "TY", "TZ")] for r in raw]
            )
        )
    }
    todo = list(bones)
    while todo:
        possible = [k for k in todo if parents[k] in p]
        if not possible:
            raise ValueError("cycle")
        for k in possible:
            b = bones[k]
            parent = parents[k]
            c = b["basis"]
            R[k] = R[parent] @ c @ dynamic(k, b.get("dof", [])) @ c.T
            p[k] = p[parent] + R[k] @ b["vector"]
            todo.remove(k)
    for i in range(len(raw)):
        yield {k: v[i] for k, v in p.items()}


def evaluate(asf, amc, factory=None):
    poses = [
        {MAP[k]: p for k, p in raw.items() if k in MAP} for raw in frames(asf, amc)
    ]
    profile = calibrate(poses[0])
    out = []
    for level, mask in enumerate(MASKS):
        for full in [False, True] if factory is None else [True]:
            solver = Solver(profile, full) if factory is None else factory(poses[0])
            scores = []
            drift = []
            flags = limits = 0
            last = None
            slip = []
            jumps = []
            for truth in poses[1:]:
                obs = {k: truth[k] for k in mask}
                r = solver.solve(obs)
                e = errors(r, truth, obs)
                scores.append(e)
                drift.append(r["drift"])
                limits += r["limits"]
                flags += bool(r["flags"])
                if last:
                    jumps.append(length(r["joints"]["Rwrist"] - last["Rwrist"]))
                    for side in "LR":
                        if truth[side + "toe"][1] < 0.035:
                            slip.append(
                                length(r["joints"][side + "toe"] - last[side + "toe"])
                            )
                last = r["joints"]
            out.append(
                dict(
                    level=level,
                    full=full,
                    n=len(scores),
                    hidden=scores[0]["n_hidden"],
                    world_m=np.mean([e["world"] for e in scores]),
                    root_m=np.mean([e["root_aligned"] for e in scores]),
                    wrist_m=np.mean([e["wrist"] for e in scores]),
                    max_drift_m=max(drift),
                    limits=limits,
                    angles=len(scores) * 4,
                    flag_frames=flags,
                    foot_shift_m=np.mean(slip) if slip else None,
                    foot_frames=len(slip),
                    wrist_step_max_m=max(jumps),
                    mapped=len(poses[0]),
                    mapping_error=None,
                )
            )
    return out


def run(folder, dest):
    d = Path(folder)
    files = [d / (s + ext) for s in ["01", "11"] for ext in [".asf", "_01.amc"]]
    manifest = {
        f.name: [f.stat().st_size, hashlib.sha256(f.read_bytes()).hexdigest()]
        for f in files
    }
    result = dict(sha=revision(), files=manifest)
    for a, b in zip(files[::2], files[1::2]):
        result[a.stem] = evaluate(a, b)
        dump(dest, result)
        print(a.name, len(result[a.stem]), flush=True)


if __name__ == "__main__":
    run(*sys.argv[1:])
