"""Small mesh and armature helpers. Authoring coordinates are millimetres."""

from math import cos, sin, pi, radians, copysign
from collections import defaultdict

import bpy
from mathutils import Vector as V

PALETTE = {
    "clay": "D6926C",
    "joint": "BB6B50",
    "nail": "EFBDA3",
    "crease": "9E5342",
    "hair": "292434",
    "ink": "132F41",
    "rubber": "202C38",
    "navy": "244B61",
    "teal": "087678",
    "jade": "1CA89F",
    "mint": "74E5CF",
    "ice": "C3E8E4",
    "pale": "E5F5F2",
    "white": "FFF8E9",
    "pearl": "F4F5EE",
    "peach": "FFAE79",
    "copper": "C47147",
    "coral": "E86550",
    "gold": "FEC352",
    "sand": "E5CBAB",
    "oak": "B87648",
    "wood": "D99B5C",
    "silver": "91AFBA",
    "steel": "527082",
    "wall": "CDE2DF",
    "floor": "EBDFCF",
    "fern": "258675",
    "leaf": "78B967",
    "soil": "754539",
    "stone": "D8E5E4",
    "glass": "B6E9F5",
    "sky": "80D9E8",
    "fog": "9BAFBE",
    "berry": "834C65",
}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def srgb(hex_code):
    def linear(s):
        v = int(s, 16) / 255
        return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4

    return tuple(linear(hex_code[i : i + 2]) for i in (0, 2, 4)) + (1,)


def material(name):
    if name in bpy.data.materials:
        return bpy.data.materials[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    p = mat.node_tree.nodes.get("Principled BSDF")
    p.inputs["Base Color"].default_value = mat.diffuse_color = srgb(PALETTE[name])
    p.inputs["Metallic"].default_value = 0.72 if name in ("copper", "steel", "silver") else 0.03
    p.inputs["Roughness"].default_value = (
        0.3 if name in ("pearl", "copper", "steel", "silver", "glass") else 0.58
    )
    return mat


def frame(direction, up=(0, 0, 1)):
    y = V(direction).normalized()
    x = y.cross(V(up)).normalized()
    if x.length < 0.5:
        x = y.cross(V((0, -1, 0))).normalized()
    return x, y, x.cross(y).normalized()


def signpower(x, e):
    return copysign(abs(x) ** e, x)


class Asset:
    def __init__(self, name):
        self.name = name
        self.verts = []
        self.polys = []
        self.surfaces = []
        self.groups = defaultdict(list)
        self.bone = None
        self.bones = {}
        self.proxies = []
        self.rig = None
        self.mesh = None

    def joint(self, name, a, b, parent=None, limits=(0, 0), pose=0, up=(0, 0, 1), axis="X", slide=False):
        require(parent is None or parent in self.bones, name + " parent")
        require(name not in self.bones and (V(a) - V(b)).length >= 1, name + " geometry")
        self.bones[name] = dict(
            head=list(a),
            tail=list(b),
            parent=parent,
            limits=list(limits),
            pose=pose,
            up=list(frame(V(b) - V(a), up)[2]),
            axis=axis,
            slide=slide,
        )
        self.bone = name

    def vertex(self, v, weights=None):
        idx = len(self.verts)
        self.verts.append(tuple(V(v) * 0.001))
        if weights is None:
            weights = {self.bone: 1} if self.bone else {}
        for group, w in weights.items():
            if w > 0:
                self.groups[(group, round(w, 6))].append(idx)
        return idx

    def face(self, ids, color, smooth=True):
        self.polys.append(tuple(ids))
        self.surfaces.append((color, smooth))

    def loft(self, rows, color, n=20, exponent=1):
        """Closed rings. Rows contain centre, radius vectors and optional skin weights."""
        last = None
        for centre, x, z, *binding in rows:
            ring = []
            for i in range(n):
                a = i * 2 * pi / n
                p = V(centre) + V(x) * signpower(cos(a), exponent) + V(z) * signpower(sin(a), exponent)
                ring.append(self.vertex(p, *binding))
            if last:
                for i in range(n):
                    self.face((last[i - 1], ring[i - 1], ring[i], last[i]), color)
            else:
                self.face(ring, color, False)
            last = ring
        self.face(reversed(last), color, False)

    def sweep(self, a, b, sections, color, n=20, e=1, up=(0, 0, 1)):
        x, y, z = frame(V(b) - V(a), up)
        self.loft([(V(a).lerp(V(b), t), x * w, z * h) for t, w, h in sections], color, n, e)

    def oval(self, c, r, color, rot=None, n=18):
        x, y, z = [V(p) for p in ((1, 0, 0), (0, 1, 0), (0, 0, 1))]
        if rot is not None:
            x, y, z = [rot @ p for p in (x, y, z)]
        rows = []
        count = max(7, n // 2)
        for j in range(count + 1):
            a = (j / count - 0.5) * (pi - 0.09)
            rows.append((V(c) + y * r[1] * sin(a), x * r[0] * cos(a), z * r[2] * cos(a)))
        self.loft(rows, color, n)

    def link(self, a, b, width, depth, color, e=0.38, n=16, up=(0, 0, 1), taper=1):
        sections = [(0, 0.79), (0.04, 0.94), (0.1, 1), (0.9, 1), (0.96, 0.94), (1, 0.79)]
        self.sweep(
            a,
            b,
            [
                (t, r * width * (1 + (taper - 1) * t) / 2, r * depth * (1 + (taper - 1) * t) / 2)
                for t, r in sections
            ],
            color,
            n,
            e,
            up,
        )

    def box(self, c, size, color, e=0.25, n=16, rot=None):
        x, y, z = size
        offset = V((0, y * 0.5, 0))
        up = V((0, 0, 1))
        if rot:
            offset = rot @ offset
            up = rot @ up
        self.link(V(c) - offset, V(c) + offset, x, z, color, e=e, n=n, up=up)

    def rod(self, a, b, r, color, n=16):
        self.sweep(
            a, b, [(0, r * 0.95, r * 0.95), (0.04, r, r), (0.96, r, r), (1, r * 0.95, r * 0.95)], color, n
        )

    def disk(self, c, r, h, color, n=32):
        d = V((0, 0, h * 0.5))
        self.rod(V(c) - d, V(c) + d, r, color, n)

    def hoop(self, c, axis, radius, wire, color, n=48, m=10):
        x, y, z = frame(axis)
        anchor = len(self.verts)
        for i in range(n):
            v = x * cos(2 * pi * i / n) + z * sin(2 * pi * i / n)
            for j in range(m):
                a = j * 2 * pi / m
                self.vertex(V(c) + v * (radius + wire * cos(a)) + y * wire * sin(a))
        for i in range(n):
            for j in range(m):

                def at(a, b):
                    return anchor + (a % n) * m + b % m

                self.face((at(i, j), at(i, j + 1), at(i + 1, j + 1), at(i + 1, j)), color)

    def finish(self):
        data = bpy.data.meshes.new(self.name + ".Geometry")
        data.from_pydata(self.verts, [], self.polys)
        require(not data.validate(), self.name + " invalid mesh")
        colors = list(dict.fromkeys(c for c, _ in self.surfaces))
        for col in colors:
            data.materials.append(material(col))
        for p, (c, smooth) in zip(data.polygons, self.surfaces):
            p.material_index = colors.index(c)
            p.use_smooth = smooth
        data.update()
        self.mesh = bpy.data.objects.new(self.name + ".Body", data)
        bpy.context.collection.objects.link(self.mesh)
        if not self.bones:
            return self.mesh
        rig = bpy.data.armatures.new(self.name + ".Skeleton")
        self.rig = bpy.data.objects.new(self.name, rig)
        bpy.context.collection.objects.link(self.rig)
        bpy.context.view_layer.objects.active = self.rig
        self.rig.select_set(True)
        bpy.ops.object.mode_set(mode="EDIT")
        for name, spec in self.bones.items():
            eb = rig.edit_bones.new(name)
            eb.head = V(spec["head"]) * 0.001
            eb.tail = V(spec["tail"]) * 0.001
            eb.align_roll(V(spec["up"]))
            if spec["parent"]:
                eb.parent = rig.edit_bones[spec["parent"]]
                eb.use_connect = (eb.parent.tail - eb.head).length < 1e-6
        bpy.ops.object.mode_set(mode="OBJECT")
        self.mesh.parent = self.rig
        mod = self.mesh.modifiers.new("Articulation", "ARMATURE")
        mod.object = self.rig
        for (bone, w), ids in self.groups.items():
            group = self.mesh.vertex_groups.get(bone) or self.mesh.vertex_groups.new(name=bone)
            group.add(ids, w, "REPLACE")
        for name, spec in self.bones.items():
            pb = self.rig.pose.bones[name]
            pb.rotation_mode = "XYZ"
            slide = spec["slide"]
            lc = pb.constraints.new("LIMIT_LOCATION" if slide else "LIMIT_ROTATION")
            lc.owner_space = "LOCAL"
            lc.use_transform_limit = True
            for axis in "xyz":
                lo, hi = spec["limits"] if axis == spec["axis"].lower() else (0, 0)
                if slide:
                    setattr(lc, "use_min_" + axis, True)
                    setattr(lc, "use_max_" + axis, True)
                else:
                    setattr(lc, "use_limit_" + axis, True)
                setattr(lc, "min_" + axis, lo * 0.001 if slide else radians(lo))
                setattr(lc, "max_" + axis, hi * 0.001 if slide else radians(hi))
            for t, amount in ((1, 0), (13, 0.5), (25, 1), (37, 0.5), (49, 0)):
                val = spec["pose"] * amount
                idx = "XYZ".index(spec["axis"])
                if slide:
                    pb.location[idx] = val * 0.001
                    pb.keyframe_insert(data_path="location", frame=t)
                else:
                    pb.rotation_euler[idx] = radians(val)
                    pb.keyframe_insert(data_path="rotation_euler", frame=t)
        action = self.rig.animation_data.action
        action.name = self.name + ".Cycle"
        for f in action.fcurves:
            for key in f.keyframe_points:
                key.interpolation = "LINEAR"
        bpy.context.scene.frame_set(1)
        return self.rig

    def select(self):
        bpy.ops.object.select_all(action="DESELECT")
        self.mesh.select_set(True)
        if self.rig:
            self.rig.select_set(True)
        bpy.context.view_layer.objects.active = self.rig or self.mesh

    def export(self, path):
        self.select()
        bpy.context.scene.frame_set(1)
        result = bpy.ops.export_scene.gltf(
            filepath=str(path),
            export_format="GLB",
            use_selection=True,
            export_yup=True,
            export_animations=bool(self.rig),
            export_animation_mode="ACTIVE_ACTIONS",
            export_frame_range=True,
            export_force_sampling=True,
            export_optimize_animation_size=False,
            export_materials="EXPORT",
            export_apply=False,
            export_skins=True,
            export_extras=False,
            export_tangents=False,
        )
        require("FINISHED" in result, self.name + " export")
