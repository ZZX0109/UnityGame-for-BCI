"""Check actual rig deformation, capsule clearances and glTF import results."""

from collections import Counter
from itertools import combinations
from math import degrees, isfinite, radians
import json, sys, struct
from pathlib import Path

import bpy
from mathutils import Vector as V
from mathutils.kdtree import KDTree

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from shapes import require

SAMPLES = (1, 13, 25, 37, 49)


def sample(obj, t):
    bpy.context.scene.frame_set(t)
    ev = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    return [ev.matrix_world @ v.co for v in ev.data.vertices]


def topology(mesh):
    # Separate intersecting layers are deliberate. Each component is closed.
    sides = Counter(
        (a, b)
        for p in mesh.data.polygons
        for a, b in zip(p.vertices, list(p.vertices)[1:] + list(p.vertices)[:1])
    )
    require(all(n == 1 and sides[b, a] == 1 for (a, b), n in sides.items()), mesh.name + " non-manifold")
    require(all(p.area > 1.0e-14 for p in mesh.data.polygons), mesh.name + " face area")
    require(all(isfinite(v.co.length) for v in mesh.data.vertices), mesh.name + " coordinates")


def bindings(mesh, rig):
    require(any(m.type == "ARMATURE" and m.object == rig for m in mesh.modifiers), mesh.name + " skin")
    names = set(rig.data.bones.keys())
    for vert in mesh.data.vertices:
        ws = [g.weight for g in vert.groups if mesh.vertex_groups[g.group].name in names]
        require(len(ws) <= 4 and min(ws or [0]) >= 0 and abs(sum(ws) - 1) < 1e-5, mesh.name + " weights")


def segment_distance(a, b, c, d):
    """Minimum distance between finite segments, including parallel or skew axes."""
    u, v = b - a, d - c

    def edge(p, x, w):
        return (p - x - w * max(0, min(1, (p - x).dot(w) / w.length_squared))).length

    values = [edge(a, c, v), edge(b, c, v), edge(c, a, u), edge(d, a, u)]
    n = u.cross(v)
    if n.length_squared > 1e-10:
        t = (c - a).cross(v).dot(n) / n.length_squared
        s = (c - a).cross(u).dot(n) / n.length_squared
        if 0 <= t <= 1 and 0 <= s <= 1:
            values.append((a + u * t - c - v * s).length)
    return min(values)


def pose_error(rig, spec):
    pb = rig.pose.bones
    result = 0
    for t in range(1, 50):
        bpy.context.scene.frame_set(t)
        amount = 1 - abs(t - 25) / 24
        for name, desc in spec.items():
            p = pb[name]
            require((p.parent.name if p.parent else None) == desc["parent"], name + " parent")
            require(
                abs((p.tail - p.head).length * 1000 - (V(desc["tail"]) - V(desc["head"])).length) < 0.01,
                name + " length",
            )
            mat = rig.convert_space(pose_bone=p, matrix=p.matrix, from_space="POSE", to_space="LOCAL")
            i = "XYZ".index(desc["axis"])
            value = mat.translation[i] * 1000 if desc["slide"] else degrees(mat.to_euler()[i])
            lower, upper = desc["limits"]
            require(lower - 0.001 <= value <= upper + 0.001, name + " joint bounds")
            result = max(result, abs(value - desc["pose"] * amount))
    require(result < 0.002, rig.name + " channel drift " + str(result))
    return result


def exercise_stops(m):
    """Overshoot both bounds on every channel, then inspect constrained pose matrices."""
    scene = bpy.context.scene
    scene.frame_set(1)
    rig = m.rig
    action = rig.animation_data.action
    rig.animation_data.action = None
    checked = 0
    try:
        for k, sign in enumerate((-1, 1)):
            for name, desc in m.bones.items():
                bone = rig.pose.bones[name]
                i = "XYZ".index(desc["axis"])
                command = desc["limits"][k] + 7 * sign
                if desc["slide"]:
                    bone.location[i] = command * 0.001
                else:
                    bone.rotation_euler[i] = radians(command)
            bpy.context.view_layer.update()
            for name, desc in m.bones.items():
                bone = rig.pose.bones[name]
                i = "XYZ".index(desc["axis"])
                mat = rig.convert_space(
                    pose_bone=bone, matrix=bone.matrix, from_space="POSE", to_space="LOCAL"
                )
                value = mat.translation[i] * 1000 if desc["slide"] else degrees(mat.to_euler()[i])
                require(
                    abs(value - desc["limits"][k]) < 0.002, name + " limit did not clamp " + str(value)
                )
                checked += 1
    finally:
        rig.animation_data.action = action
        scene.frame_set(1)
    return checked


def clearance(rig, radii):
    distances = []
    for t in range(1, 50):
        bpy.context.scene.frame_set(t)
        for a, b in combinations(radii, 2):
            if a.split(".")[0] == b.split(".")[0]:
                continue
            p, q = rig.pose.bones[a], rig.pose.bones[b]
            gap = segment_distance(p.head, p.tail, q.head, q.tail) * 1000 - radii[a] - radii[b]
            distances.append((gap, a, b, t))
    minimum = min(distances)
    require(minimum[0] >= 0, rig.name + " proxy collision " + str(minimum))
    return {"pairsPerFrame": len(distances) // 49, "minMm": round(minimum[0], 4), "pair": minimum[1:]}


def cloud_delta(a, b):
    def directed(src, dst):
        tree = KDTree(len(dst))
        for i, p in enumerate(dst):
            tree.insert(p, i)
        tree.balance()
        return max(tree.find(p)[2] for p in src)

    return max(directed(a, b), directed(b, a)) * 1000


def before_export(m):
    topology(m.mesh)
    out = {"vertices": len(m.verts), "triangles": sum(len(f) - 2 for f in m.polys), "bones": len(m.bones)}
    if m.rig:
        bindings(m.mesh, m.rig)
        out["maxCommandErrorDegOrMm"] = round(pose_error(m.rig, m.bones), 7)
        if m.proxies:
            out["capsules"] = clearance(m.rig, dict(m.proxies))
        if m.name in ("HumanLeft", "HumanRight", "BionicRight"):
            bpy.context.scene.frame_set(1)
            p = m.rig.pose.bones
            start = p["Index.DIP"].tail.copy()
            thumb = p["Thumb.IP"].tail.copy()
            require((thumb.x > 0) == (m.name == "HumanLeft"), m.name + " thumb side")
            bpy.context.scene.frame_set(25)
            require(p["Index.DIP"].tail.z < start.z - 0.04, m.name + " flexion")
            require(abs(p["Thumb.IP"].tail.x) < abs(thumb.x), m.name + " opposition")
            out["indexDropMm"] = round((start.z - p["Index.DIP"].tail.z) * 1000, 3)
        if m.name == "ParallelJaw":
            apertures = []
            for t in (1, 13, 25):
                bpy.context.scene.frame_set(t)
                p = m.rig.pose.bones
                apertures.append(round((p["JawB"].tail.x - p["JawA"].tail.x) * 1000 - 20, 3))
            require(apertures == [65, 52.5, 40], "pad centres")
            out["aperturesMm"] = apertures
    return out


def round_trip(path, m):
    data = path.read_bytes()
    magic, version, length, jlen, kind = struct.unpack_from("<4sIII4s", data)
    require(magic == b"glTF" and version == 2 and length == len(data) and kind == b"JSON", "glTF header")
    manifest = json.loads(data[20 : 20 + jlen])
    channels = sum(len(a["channels"]) for a in manifest.get("animations", []))
    require(bool(channels) == bool(m.rig), m.name + " animation")
    times = SAMPLES if m.rig else (1,)
    originals = {t: sample(m.mesh, t) for t in times}
    prior = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(path), merge_vertices=False, disable_bone_shape=True)
    observed = set(bpy.context.scene.objects) - prior
    meshes = [o for o in observed if o.type == "MESH"]
    rigs = [o for o in observed if o.type == "ARMATURE"]
    require(len(meshes) == 1 and len(rigs) == int(bool(m.rig)), m.name + " GLB objects")
    if m.rig:
        bindings(meshes[0], rigs[0])
        actual = {b.name: (b.parent.name if b.parent else None) for b in rigs[0].data.bones}
        require(actual == {n: b["parent"] for n, b in m.bones.items()}, m.name + " GLB hierarchy")
    errors = []
    for t in times:
        delta = cloud_delta(originals[t], sample(meshes[0], t))
        errors.append(round(delta, 7))
        require(delta < 0.02, m.name + " glTF deformation mismatch " + str((t, delta)))
    for obj in observed:
        bpy.data.objects.remove(obj, do_unlink=True)
    bpy.context.scene.frame_set(1)
    return dict(channels=channels, frames=list(times), bidirectionalVertexErrorMm=errors)


def verify_one(m, path):
    m.finish()
    report = before_export(m)
    metadata = json.loads(path.with_suffix(".json").read_text())
    require(
        metadata["bones"] == m.bones
        and metadata["proxyRadiusMm"] == dict(m.proxies)
        and metadata["vertices"] == len(m.verts)
        and metadata["name"] == m.name,
        m.name + " metadata mismatch",
    )
    if m.rig:
        report["limitStopsExercised"] = exercise_stops(m)
    report["glb"] = round_trip(path, m)
    print(m.name, report, flush=True)
    return report


def mirror_check(left, right):
    # Compare homologous bones through every phase, not just neutral rest positions.
    largest = 0.0
    for t in range(1, 50):
        bpy.context.scene.frame_set(t)
        for name in right.rig.pose.bones.keys():
            for attr in ("head", "tail"):
                expected = getattr(left.rig.pose.bones[name], attr).copy()
                expected.x *= -1
                actual = getattr(right.rig.pose.bones[name], attr)
                largest = max(largest, (actual - expected).length * 1000)
    require(largest < 0.002, "mirror drift")
    return round(largest, 6)


def counterexamples():
    from hands import hand
    from studio import scene_setup
    from copy import deepcopy

    scene_setup()
    a, b = hand(-1), hand()
    a.finish()
    b.finish()
    mirror = mirror_check(a, b)
    rejected = []

    def must_fail(tag, f):
        try:
            f()
        except ValueError:
            rejected.append(tag)
        else:
            raise ValueError("Fault escaped " + tag)

    invalid = deepcopy(a.bones)
    invalid["Index.PIP"]["limits"] = [-10, 10]
    must_fail("PIP beyond bounds", lambda: pose_error(a.rig, invalid))
    inflated = dict(b.proxies)
    inflated["Middle.MCP"] = 18
    must_fail("overlapping finger capsules", lambda: clearance(b.rig, inflated))
    v = a.mesh.data.vertices[0]
    group = a.mesh.vertex_groups[v.groups[0].group]
    group.remove([0])
    must_fail("unbound vertex", lambda: bindings(a.mesh, a.rig))
    return {"mirroredEndpointsMaxMm": mirror, "faultsRejected": rejected}


def seated_check(m):
    # Both footplates are modelled with a top at 58 mm.
    heights = []
    deltas = []
    wrist = m.rig.pose.bones["L.Wrist"]
    for t in range(1, 50):
        points = sample(m.mesh, t)
        heights.append(min(p.z for p in points) * 1000)
        deltas.append(wrist.tail.y * 1000)
    require(min(heights) >= 58, "shoe below footplate")
    advance = deltas[0] - deltas[24]
    require(advance > 40, "reach should advance")
    return {
        "minSoleHeightMm": round(min(heights), 3),
        "minFootplateGapMm": round(min(heights) - 58, 3),
        "leftHandForwardMm": round(advance, 3),
    }


def load_blend(path, expected):
    bpy.ops.wm.open_mainfile(filepath=str(path), load_ui=False)
    sc = bpy.context.scene
    require(sc.frame_start == 1 and sc.frame_end == 49 and sc.render.fps == 24, "sequence settings")
    for name in expected:
        rig = bpy.data.objects[name]
        require(rig.animation_data and rig.animation_data.action, "missing blend action")
        bindings(bpy.data.objects[name + ".Body"], rig)
        require(all(p.constraints for p in rig.pose.bones), name + " editable constraints")
    return list(expected)


if __name__ == "__main__":
    from hands import hand, gripper
    from seated import person, wheelchair
    from room import interior, shelf, desk, mug
    from studio import scene_setup

    out = Path(sys.argv[sys.argv.index("--") + 1]).resolve()
    report = {"blender": bpy.app.version_string, "frames": 49, "fps": 24, "assets": {}}
    for m in (
        hand(-1),
        hand(),
        hand(1, True),
        gripper(),
        person(),
        wheelchair(),
        interior(),
        shelf(),
        desk(),
        mug(),
    ):
        scene_setup()
        result = verify_one(m, out / (m.name + ".glb"))
        if m.name == "Seated":
            result["motion"] = seated_check(m)
        report["assets"][m.name] = result
    report.update(counterexamples())
    report["editable"] = {
        "Hands": load_blend(
            out / "Hands.blend", ("HumanLeft", "HumanRight", "BionicRight", "ParallelJaw")
        ),
        "SeatedRoom": load_blend(out / "SeatedRoom.blend", ("Seated",)),
    }
    (out / "Checks.json").write_text(json.dumps(report, indent=2) + "\n")
    print("All rig and interchange checks passed.")
