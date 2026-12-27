"""Blender 4.3: build the original generic research rig from F simulation steps."""

import bpy
from mathutils import Vector
import sys
import json
from pathlib import Path

scene = bpy.context.scene
source, destination = map(Path, sys.argv[sys.argv.index("--") + 1 :])
rows = [json.loads(line) for line in source.read_text().splitlines()]
if not rows or any(
    r["module"] != "F" or not r["valid"] or r["sample_index"] != i
    for i, r in enumerate(rows)
):
    raise ValueError("need valid contiguous F replay")
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.fps = 25
scene.frame_start = 0
scene.frame_end = len(rows) - 1


def material(name, rgb, alpha=1.0, metal=0.18):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    node = m.node_tree.nodes.get("Principled BSDF")
    node.inputs["Base Color"].default_value = (*rgb, 1)
    node.inputs["Metallic"].default_value = metal
    node.inputs["Roughness"].default_value = 0.36
    node.inputs["Alpha"].default_value = alpha
    m.diffuse_color = (*rgb, alpha)
    if alpha < 1:
        m.surface_render_method = "DITHERED"
    return m


skin = material("estimated body", (0.47, 0.75, 0.8), 0.46)
shell = material("anodised teal", (0.025, 0.46, 0.45), metal=0.52)
strap = material("padded cuff", (0.06, 0.11, 0.15))
joint = material("axis", (0.97, 0.43, 0.12))
goal = material("target", (0.95, 0.77, 0.32), 0.56)
nodes = {}


def pos(v):
    return Vector((v[0], -v[2], v[1]))


def node(name, mat, shape):
    if name in nodes:
        return nodes[name]
    if shape == "sphere":
        bpy.ops.mesh.primitive_uv_sphere_add(segments=24, ring_count=12, radius=1)
    elif shape == "bar":
        bpy.ops.mesh.primitive_cylinder_add(vertices=24, radius=1, depth=1)
    elif shape == "ring":
        bpy.ops.mesh.primitive_torus_add(
            major_radius=1, minor_radius=0.13, major_segments=36, minor_segments=8
        )
    else:
        bpy.ops.mesh.primitive_cube_add(size=1)
    obj = bpy.context.object
    obj.name = name
    obj.data.materials.append(mat)
    obj.rotation_mode = "QUATERNION"
    if shape != "box":
        for face in obj.data.polygons:
            face.use_smooth = True
    nodes[name] = obj
    return obj


def pose(name, mat, shape, xyz, scale, axis=None, animated=False):
    obj = node(name, mat, shape)
    obj.location = xyz
    obj.scale = scale
    if axis is not None:
        obj.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(
            axis.normalized()
        )
    if animated:
        for attr in ("location", "rotation_quaternion", "scale"):
            obj.keyframe_insert(data_path=attr, frame=frame)
    return obj


def beam(name, a, b, r, mat=skin, animated=False, box=False):
    v = b - a
    return pose(
        name, mat, "box" if box else "bar", (a + b) * 0.5, (r, r, v.length), v, animated
    )


def ball(name, p, r, mat, animated=False):
    return pose(name, mat, "sphere", p, (r, r, r), None, animated)


for frame, row in enumerate(rows):
    s = row["state"]
    j = {k: pos(v) for k, v in s["joints"].items()}
    if frame == 0:
        pose("Seat", strap, "box", (0, 0, 0.41), (0.53, 0.42, 0.066))
        pose("Back", strap, "box", (0, 0.175, 0.745), (0.51, 0.075, 0.64))
        pose("Mount", shell, "box", (-0.315, 0.18, 0.74), (0.055, 0.055, 0.75))
        ball("Target", pos(s["target"]), 0.035, goal)
        ball("Head", j["head"], 0.102, skin)
        pose(
            "Trunk",
            skin,
            "sphere",
            (j["pelvis"] + j["chest"]) * 0.5,
            (0.17, 0.12, 0.30),
        )
        for side in ["L", "R"]:
            for a, b, r in [
                ("hip", "knee", 0.065),
                ("knee", "ankle", 0.048),
                ("heel", "toe", 0.038),
            ]:
                beam(side + a, j[side + a], j[side + b], r)
            for part in ["hip", "knee", "ankle"]:
                ball(side + part + " pivot", j[side + part], 0.054, skin)
        beam("L upper", j["Lshoulder"], j["Lelbow"], 0.042)
        beam("L fore", j["Lelbow"], j["Lwrist"], 0.035)
        beam("L hand", j["Lwrist"], j["Lhand"], 0.029)
    lateral = Vector((-0.076, 0, 0))
    for part in ("shoulder", "elbow", "wrist"):
        ball("R " + part, j["R" + part], 0.043, skin, True)
    for a, b, width in [("shoulder", "elbow", 0.046), ("elbow", "wrist", 0.036)]:
        start = j["R" + a]
        end = j["R" + b]
        v = end - start
        beam("R " + a + " tissue", start, end, width, skin, True)
        beam("Exo " + a, start + lateral, end + lateral, 0.032, shell, True, True)
        for u in [0.36, 0.64]:
            q = start + u * v
            beam(
                f"{a} cuff {u}", q - 0.07 * v, q + 0.07 * v, width + 0.009, strap, True
            )
            beam(f"{a} mount {u}", q + lateral, q, 0.013, shell, True)
        pose(
            a + " sleeve", shell, "ring", start + v * 0.5, (width + 0.01,) * 3, v, True
        )
    beam("R hand", j["Rwrist"], j["Rhand"], 0.03, skin, True)
    base = j["Rshoulder"] + lateral
    beam("Shoulder pivot", base, base + Vector((0, 0.18, 0)), 0.024, shell, True)
    axis = pos(s["axis"])
    beam("Elbow axis", axis + lateral * 1.28, axis - lateral * 0.8, 0.019, joint, True)
    beam("Motor housing", axis + lateral, axis + lateral * 1.25, 0.047, strap, True)
    ball("Bearing", axis + lateral * 1.3, 0.022, joint, True)
    # Length and sign indicate simulated elbow assist about the transverse axis.
    direction = Vector((1, 0, 0)).cross(j["Rwrist"] - axis).normalized()
    amount = float(s["assist_Nm"][1])
    arrow = j["Rwrist"] + lateral
    beam(
        "Virtual assist",
        arrow,
        arrow + direction * (amount * 0.065 + 0.00001),
        0.007,
        joint,
        True,
    )
    if frame % 4 == 1:
        ball("Path " + str(frame), j["Rwrist"], 0.005, joint)
scene.frame_set(0)
bpy.ops.export_scene.gltf(
    filepath=str(destination),
    export_format="GLB",
    export_animations=True,
    export_animation_mode="SCENE",
    export_frame_range=True,
    export_force_sampling=True,
    export_anim_scene_split_object=False,
)
print("R6 frames", len(rows), "objects", len(nodes))
