"""Independent reconstruction from RH5DG2_GitHub_Review_20261215.md, sections 2–5.
This is NOT the missing companion script or a Unity run. All inputs are synthetic.
df4c7c6's formulas are intentionally frozen here, including their defects.
"""
import argparse
import csv
import hashlib
import json
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np


CENTER = np.array([.110, .036, .152])
AXIS = np.array([-.38, -.23, .90])
AXIS /= np.linalg.norm(AXIS)
U = np.cross([0., 1., 0.], AXIS)
U /= np.linalg.norm(U)
AXES = np.array([U, np.cross(AXIS, U), AXIS])
FINGERS = ("thumb", "index", "middle", "ring", "pinky")
DRIVES = ([10, 11, 12], [4, 5, 9], [2, 3, 8], [1, 7], [0, 6])


def check_urdf(model, path):
    links = model["nodes"]
    source = ET.parse(path)
    joints = {j.get("name"): j for j in source.findall("joint")}
    if len(joints) != len(links)-1:
        raise ValueError("joint count")
    for link in links[1:]:
        joint = joints[link["joint"]]
        if joint.find("child").get("link") != link["link"] or (
                joint.find("parent").get("link") != links[link["parent"]]["link"]):
            raise ValueError("hierarchy")
        for key in ("xyz", "rpy"):
            np.testing.assert_allclose(link[key], np.fromstring(joint.find("origin").get(key), sep=" "))
        if joint.get("type") == "fixed":
            if link["drive"] != -1:
                raise ValueError("fixed")
            continue
        np.testing.assert_allclose(link["axis"], np.fromstring(joint.find("axis").get("xyz"), sep=" "))
        for attr in ("lower", "upper"):
            np.testing.assert_allclose(link[attr], float(joint.find("limit").get(attr)))
        mimic = joint.find("mimic")
        if mimic is not None:
            np.testing.assert_allclose([link["ratio"], link["offset"]],
                                       [float(mimic.get("multiplier")), float(mimic.get("offset", 0))])
        name = joint.get("name") if mimic is None else mimic.get("joint")
        if name != model["names"][link["drive"]]:
            raise ValueError("drive name")
    return hashlib.sha256(path.read_bytes()).hexdigest()


def rotate(axis, angle):
    x, y, z = axis
    k = np.array([[0, -z, y], [z, 0, -x], [-y, x, 0]])
    return np.eye(3) + np.sin(angle)*k + (1-np.cos(angle))*(k @ k)


class Model:
    def __init__(self, model):
        self.nodes = model["nodes"]
        self.chains = []
        for i, n in enumerate(self.nodes):
            n["fixed"] = np.eye(3)
            for j in (2, 1, 0):
                n["fixed"] = n["fixed"] @ rotate(np.eye(3)[j], n["rpy"][j])
        for name in FINGERS:
            i = next(i for i, n in enumerate(self.nodes) if n["link"] == f"right_{name}_force_sensor")
            chain = []
            while i >= 0:
                chain.append(self.nodes[i])
                i = self.nodes[i]["parent"]
            self.chains.append(chain[::-1])

    def pad(self, q, finger):
        p, r = np.zeros(3), np.eye(3)
        for n in self.chains[finger]:
            p += r @ n["xyz"]
            r = r @ n["fixed"]
            if n["drive"] >= 0:
                r = r @ rotate(n["axis"], q[n["drive"]]*n["ratio"]+n["offset"])
        return p+r @ [0., .001, -.005], r[:, 2]


def separation(point, cylinder=False):
    p = AXES @ (point-CENTER)
    d = np.abs(p)-[.019, .019, .013]
    if cylinder:
        d = np.array([np.linalg.norm(p[:2])-.019, d[2]])
    old = max(d)-.006
    exact = np.linalg.norm(np.maximum(0., d))+min(max(d), 0.)-.006
    return old, exact


def pinch(t):
    return np.array([.09, .14, .24, 0., .77+.50*t, .04+.16*t, .17, .16, .21, .15-.09*t,
                     1.074+.005*t, .044+.191*t, .47-.143*t])


def simulate(fk, start, goal, cylinder):
    """After the new set point reaches the drive queue, reproduce 80 legacy ticks."""
    q = start.copy()
    log = []
    for frame in range(80):
        next_q = q+np.clip(goal-q, -.1, .1)
        level = np.zeros(5)
        for i, drives in enumerate(DRIVES):
            def gap(pose):
                return separation(fk.pad(pose, i)[0], cylinder)[0]
            old, new = gap(q), gap(next_q)
            if new < 0:
                level[i] = -new/.003
                if new < old:
                    a, b = 0., 1.
                    test = next_q.copy()
                    for _ in range(10):
                        mid = (a+b)*.5
                        test[drives] = q[drives]+mid*(next_q[drives]-q[drives])
                        if gap(test) < min(0, old):
                            b = mid
                        else:
                            a = mid
                    next_q[drives] = q[drives]+a*(next_q[drives]-q[drives])
            level[i] = np.clip(max(level[i], -gap(next_q)/.003)-.03, 0., 1.)
        q = next_q
        if frame in (0, 5, 15, 79):
            log.append(dict(frame=frame, levels=level.tolist(),
                            legacy_gaps_mm=[1000*separation(fk.pad(q, j)[0], cylinder)[0] for j in range(5)]))
    return log


def negative(folder, model, fk):
    folder.mkdir(parents=True, exist_ok=False)
    gap = np.linalg.norm(fk.pad(np.zeros(13), 0)[0]-fk.pad(np.zeros(13), 1)[0])-.012
    with (folder/"ab.csv").open("w", newline="", encoding="utf8") as f:
        out = csv.writer(f)
        out.writerow(["method", "frame", "desired", "gap", "microseconds", "limits", "status", "mode",
                      "input_hash", "source", *model["names"]])
        for method in ("A", "B"):
            for i in range(960):
                n = i % 480
                invalid = 430 <= n < 440 or 450 <= n < 460
                reason = ("joints/plane" if n < 440 else "disconnected") if invalid else (
                    "A: outside pinch" if method == "B" else "")
                # Test-only synthetic identifiers. Both requests see the same bogus input.
                key = hashlib.sha256(f"negative-fixture-{i}".encode()).hexdigest()
                out.writerow([method, i, 0, -1 if invalid else gap, 0, "", reason, "" if invalid else "A",
                              key, "SYNTHETIC", *(["" if invalid else 0]*13)])


def reproduce(root, urdf=None, directory=None):
    path = root/"Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json"
    model = json.loads(path.read_text(encoding="utf-8-sig"))
    result = dict(origin="Reconstructed in Python from the 2026-12-15 review of df4c7c6. Not Unity or hardware.",
                  model_sha256=hashlib.sha256(path.read_bytes()).hexdigest())
    if urdf:
        result["matched_urdf_sha256"] = check_urdf(model, urdf)
    fk = Model(model)
    edge = []
    for v in (.70, .75, .76, .77):
        q = np.zeros(13)
        q[[4, 5, 9]] = [.60, .15, v]
        p = fk.pad(q, 1)[0]
        old, exact = separation(p)
        edge.append(dict(q9=v, abs_local_mm=abs(1000*(AXES @ (p-CENTER))).tolist(),
                         legacy_mm=1000*old, euclidean_mm=1000*exact))
    result["foam"] = edge
    result["cylinder_rim_mm"] = [x*1000 for x in separation(CENTER+.023*U+.018*AXIS, True)]
    trip = pinch(.89)
    trip[[2, 8]] = [1.15, .22]
    wrap = np.array(model["hi"])*.86
    wrap[[3, 5]] = 0.
    result["legacy_grasps"] = {
        name+"_"+initial: simulate(fk, start, q, name=="wrap")
        for name, q in (("pinch", pinch(1)), ("tripod", trip), ("wrap", wrap))
        for initial, start in (("pinch0", pinch(0)), ("open", np.zeros(13)))
    }
    p, normal = fk.pad(pinch(1), 0)
    probe = p+.0075*normal
    result["legacy_probe_distance_mm"] = [1000*np.linalg.norm(fk.pad(pinch(1), j)[0]-probe) for j in range(5)]
    angles = {}
    for mcp in [88, 89, 90, 91, 92]:
        def direction(a):
            return np.array([0., np.cos(np.deg2rad(a)), -np.sin(np.deg2rad(a))])
        a, b = .043*direction(mcp), .025*direction(mcp+60)
        axis = np.cross(a, [0., 0., -1.])
        if axis @ axis < 1e-8:
            axis = [-1., 0., 0.]
        signed = np.sign(axis @ np.cross(a, b))*np.rad2deg(np.arctan2(np.linalg.norm(np.cross(a, b)), a @ b))
        angles[mcp] = dict(raw_deg=signed, limited_deg=max(signed, 0.))
    result["legacy_pip"] = angles
    # Endpoints equal => Unity InverseLerp returns zero by definition.
    ratio = (.014+.064)*np.hypot(.26, .9656)/np.hypot(.072, .009)
    result["legacy_calibration_mm"] = dict(default=64*np.clip((ratio-.19444)/(1.08333-.19444), 0., 1.),
                                          duplicate=0.)
    result["legacy_q0_after_gap_rad"] = {}
    for ms in (149, 150, 151, 300):
        pending = [(0., .5), (ms/1000, 0.)]
        drive = 0.
        while pending and pending[0][0] <= ms/1000-.060+1e-7:
            drive = pending.pop(0)[1]
        result["legacy_q0_after_gap_rad"][ms] = min(drive, 4*min(.05, ms/1000))
    world = CENTER[[1, 2, 0]]*[1, 1, -1]
    result["pico_fixture_m"] = dict(old=world.tolist(), expected=(world+[0, -.15, .66]).tolist())
    if directory:
        negative(directory, model, fk)
    return result


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("project", type=Path)
    ap.add_argument("--urdf", type=Path)
    ap.add_argument("--negative", type=Path, help="Must be a new directory")
    args = ap.parse_args()
    print(json.dumps(reproduce(args.project, args.urdf, args.negative), indent=2))
