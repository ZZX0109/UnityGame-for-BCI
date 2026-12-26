"""Build the original M10 bust, test each channel and round-trip its FBX.

blender -b -t 2 --python-exit-code 1 --python face_model.py -- OUTPUT_DIR
Add --no-render after OUTPUT_DIR for an export-only check. Use a fresh process.
"""
import argparse
import itertools
import json
import sys
from math import cos, exp, pi, radians, sin, sqrt
from pathlib import Path

import bpy
import numpy as np

CHANNELS = ("JawOpen", "SmileLeft", "SmileRight", "BrowLeft", "BrowRight")
NEUTRAL = (0.,) * 5
# Model in centimetres, emit metres. Camera looks along +Y. +X is anatomical left.
PALETTE = {
    "Warm clay": "ECA77C", "Peach": "E58369", "Mouth": "572636", "Lip": "B64D42",
    "Ivory": "FFF8E9", "Coffee": "422D35", "Iris": "784539", "Ink": "241D2B",
    "Hair": "3E2B37", "Fringe": "503240", "Ocean": "13777B", "Seafoam": "70D7C0",
}


def check(ok, reason):
    if not ok:
        raise ValueError(reason)


def rgb(code):
    def linear(i):
        v = int(code[i:i+2], 16) / 255
        return v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4
    return tuple(linear(i) for i in (0, 2, 4)) + (1.,)


def material(name, code):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = mat.diffuse_color = rgb(code)
    bsdf.inputs["Roughness"].default_value = .34 if name in ("Ink", "Iris") else .66
    return mat


def smooth(a, b, x):
    t = min(1., max(0., (x-a) / (b-a)))
    return t*t*(3.-2.*t)


def front(x, z):
    t = z/10.5
    return -8.75*sqrt(max(0., 1.-t*t-(x/(8.4*(1.+.12*t)))**2))


def jaw(z):
    return 1.85*smooth(3.7, 6.5, -z)


class Sculpt:
    def __init__(self):
        self.points, self.faces, self.colors = [], [], []

    def patch(self, name, segment_count, latitudes, point):
        """Closed UV sphere topology. point(unit_x, unit_y, unit_z, weights)."""
        last = []
        for i in range(latitudes+1):
            lat = (i/latitudes - .5)*pi
            row = []
            for j in range(1 if i in (0, latitudes) else segment_count):
                lon = j*2*pi/segment_count
                p = (sin(lon)*cos(lat), -cos(lon)*cos(lat), sin(lat))
                row.append(len(self.points))
                self.points.append(lambda w, p=p: point(*p, w))
            if last:
                for j in range(segment_count):
                    a, b = j % len(last), (j+1) % len(last)
                    c, d = (j+1) % len(row), j % len(row)
                    self.faces.append(tuple(dict.fromkeys([last[a], last[b], row[c], row[d]])))
                    self.colors.append(list(PALETTE).index(name))
            last = row

    def ball(self, name, center, size, angle=0., segments=14, rings=8):
        a = radians(angle)
        def point(u, v, t, w):
            x, y, z = u*size[0], v*size[1], t*size[2]
            return (center[0]+cos(a)*x-sin(a)*z, center[1]+y,
                    center[2]+sin(a)*x+cos(a)*z)
        self.patch(name, segments, rings, point)

    def feature(self, name, x0, z0, width, height, lift, depth, arch=0., brow=False,
                cheek=False, slope=0., segments=18, rings=8):
        """Local surface coordinates keep features attached to curved cheeks."""
        def point(u, v, t, w):
            x = x0+width*u
            z = z0+height*t+arch*(1.-u*u)+u*slope
            if brow:
                z += w[3 if x0 > 0 else 4]*(1.18 - .18*u*(1 if x0 > 0 else -1))
            if cheek:
                z += .52*w[1 if x0 > 0 else 2]
            return (x, front(x, z)+depth*v-lift, z)
        self.patch(name, segments, rings, point)

    def sculpt_head(self):
        def head(u, v, t, w):
            x, y, z = 8.4*u*(1.+.12*t), 8.75*v, 10.5*t
            # Localised cheek raise and brow ridge. The eyes remain stationary.
            face = smooth(0., 5., -y)*smooth(0., 2., abs(x))
            cheek = w[1 if x > 0 else 2]*exp(-((abs(x)-4.)**2+(z+2.6)**2)/4.)
            ridge = w[3 if x > 0 else 4]*exp(-((abs(x)-3.)**2+(z-3.6)**2)/3.)
            return x, y, z-jaw(z)*w[0]+face*(.31*cheek+.20*ridge)
        self.patch("Warm clay", 40, 28, head)
        for side in (-1, 1):
            self.ball("Warm clay", (side*8., -.1, -.75), (1.62, 1.14, 2.2), side*-10)
            self.ball("Peach", (side*8.46, -.82, -.85), (.78, .46, 1.26), side*-10)
            self.feature("Peach", side*4.46, -2.08, 1.25, .54, .055, .11, cheek=True)
            self.feature("Ivory", side*3.30, .12, 1.51, 1.55, .06, .45)
            self.feature("Coffee", side*3.13, .18, 1.08, 1.32, .29, .34)
            self.feature("Iris", side*3.13, .13, .96, 1.19, .40, .26)
            self.feature("Ink", side*3.13, .29, .71, .90, .57, .20)
            self.feature("Ivory", side*3.13-.31, .81, .24, .24, .77, .1, segments=10, rings=6)
            self.feature("Ivory", side*3.13+.29, -.20, .09, .09, .75, .08, segments=8, rings=4)
            self.feature("Hair", side*3.44, 2.68, 1.81, .36, .14, .20, arch=.55,
                         brow=True, slope=-side*.18, segments=22)
        self.ball("Warm clay", (0., -8.44, -1.19), (.93, .95, 1.13), segments=20, rings=12)
        for side in (-1, 1):
            self.ball("Lip", (side*.42, -9.12, -1.77), (.14, .095, .09), 10*side, 8, 4)
        for inner in (False, True):
            def mouth(u, v, t, w, inner=inner):
                u, t = t, -u  # Sections run across the aperture, poles at corners.
                # Half-ellipse aperture plus independent corner pulls. Project the
                # open lip onto the jaw-deformed surface using a monotone inverse.
                lift = w[1 if u > 0 else 2]*smooth(0., 1., abs(u))
                x = u*((2.72 if inner else 3.)+.55*lift)
                z = -4.16+.16*u*u+t*(.21 if inner else .52)+1.20*lift
                z += w[0]*(1.10*t-1.10+.23*u*u)
                lo, hi = z, z+1.85
                for _ in range(13):
                    m = (lo+hi)*.5
                    if m-w[0]*jaw(m) < z:
                        lo = m
                    else:
                        hi = m
                return x, front(x, (lo+hi)*.5)-(.34 if inner else .13)+v*.13, z
            self.patch("Mouth" if inner else "Lip", 14, 24, mouth)

    def sculpt_hair(self):
        # A rounded cap and three overlapping, tilted locks with a soft side part.
        self.ball("Hair", (0., 2.65, 4.35), (9.17, 7.97, 7.58), segments=32, rings=18)
        for s in (-1, 1):
            self.ball("Hair", (s*7.67, -.69, 4.21), (1.39, 3.12, 4.74), s*9, 18, 12)
        self.ball("Hair", (.1, -.64, 8.11), (8.32, 5.51, 4.17), 4, 28, 16)
        self.ball("Hair", (5.44, -4.32, 6.95), (2.39, 2.46, 3.83), 39, 24, 14)
        self.ball("Fringe", (-2.10, -5.09, 8.04), (6.98, 2.92, 3.07), 24, 30, 14)
        self.ball("Hair", (-3.12, -5.04, 6.95), (5.53, 2.81, 2.48), 23, 26, 12)

    def sculpt_bust(self):
        self.ball("Warm clay", (0., 1., -9.6), (3.59, 3.75, 5.06), segments=24, rings=12)
        self.ball("Ocean", (0., 1., -14.83), (9.64, 5.64, 3.09), segments=32, rings=14)
        self.ball("Seafoam", (0., .41, -12.57), (4.59, 4.68, 1.41), segments=26, rings=10)

    def coordinates(self, weights):
        return np.asarray([fn(weights) for fn in self.points], dtype=np.float32) * .01

    def make(self):
        self.sculpt_head()
        self.sculpt_hair()
        self.sculpt_bust()
        mesh = bpy.data.meshes.new("M10Face")
        mesh.from_pydata(self.coordinates(NEUTRAL).tolist(), [], self.faces)
        check(not mesh.validate(), "Invalid topology")
        mesh.update()
        for name, color in PALETTE.items():
            mesh.materials.append(material(name, color))
        for poly, index in zip(mesh.polygons, self.colors):
            poly.material_index = index
            poly.use_smooth = True
        obj = bpy.data.objects.new("M10Face", mesh)
        bpy.context.collection.objects.link(obj)
        obj.shape_key_add(name="Basis")
        for name, weights in zip(CHANNELS, np.eye(5)):
            key = obj.shape_key_add(name=name, from_mix=False)
            key.data.foreach_set("co", self.coordinates(weights).ravel())
            key.slider_min = key.value = 0.
            key.slider_max = 1.
        return obj


def coords(key):
    out = np.empty(len(key.data)*3, dtype=np.float32)
    key.data.foreach_get("co", out)
    return out.reshape(-1, 3)


def validate(obj):
    mesh = obj.data
    keys = mesh.shape_keys.key_blocks
    check(set(keys.keys()) == {"Basis", *CHANNELS}, "Missing or extra morph")
    mesh.calc_loop_triangles()
    faces = np.array([tri.vertices[:] for tri in mesh.loop_triangles])
    check(len(faces) < 16000, "Budget exceeded")
    check(all(len(p.vertices) >= 3 for p in mesh.polygons), "Invalid face")
    basis = coords(keys["Basis"])
    check(np.isfinite(basis).all(), "Invalid coordinates")
    result = {"vertices": len(basis), "triangles": len(faces), "channels": {}}
    offsets = []
    for name in CHANNELS:
        key = keys[name]
        check(key.value == 0. and key.slider_min == 0. and key.slider_max == 1., name+" range")
        delta = coords(key)-basis
        offsets.append(delta)
        dist = np.linalg.norm(delta, axis=1)
        moved = dist > 1.e-6
        check(moved.sum() > 100 and .009 < dist.max() < .032, name+" ineffective")
        if name != "JawOpen":
            sign = 1 if name.endswith("Left") else -1
            check((sign*basis[moved, 0] > 0.).all(), name+" wrong side")
            check(delta[moved, 2].max() > .010, name+" not raised")
        else:
            check(delta[:, 2].min() < -.017, name+" not opening")
        result["channels"][name] = {"moved_vertices": int(moved.sum()),
                                    "max_mm": round(float(dist.max()*1000), 3)}

    def normals(vertices):
        a, b, c = vertices[faces].transpose(1, 0, 2)
        n = np.cross(b-a, c-a)
        length = np.linalg.norm(n, axis=1)
        check(np.isfinite(n).all() and length.min() > 1.e-10, "Degenerate triangle")
        return n/length[:, None]

    base_normals = normals(basis)
    for pose in itertools.product((0, 1), repeat=5):
        blended = basis + sum(w*d for w, d in zip(pose, offsets))
        dot = (normals(blended)*base_normals).sum(axis=1)
        check(np.min(dot) > 0., f"Flipped triangle at pose {pose}, face {np.argmin(dot)}")
    # Exercise one continuous, opposing left/right blend too.
    for k in range(1, 10):
        t = k/10.
        weights = (t, t, 1.-t, 1.-t, t)
        pose = basis + sum(w*d for w, d in zip(weights, offsets))
        check(((normals(pose)*base_normals).sum(axis=1) > 0.).all(), "Interior normal flip")
    result["tested_corners"] = 32
    result["tested_interior_poses"] = 9
    return result


def export_and_verify(obj, path):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.export_scene.fbx(filepath=str(path), use_selection=True, object_types={'MESH'},
                             use_mesh_modifiers=False, bake_anim=False, use_custom_props=False,
                             axis_forward='-Z', axis_up='Y', apply_unit_scale=True)
    bpy.ops.import_scene.fbx(filepath=str(path), use_anim=False, use_image_search=False)
    imported, = bpy.context.selected_objects
    summary = validate(imported)
    for name in ("Basis", *CHANNELS):
        a = coords(obj.data.shape_keys.key_blocks[name])
        b = coords(imported.data.shape_keys.key_blocks[name])
        check(np.allclose(a, b, atol=1.e-6, rtol=0.), name+" FBX round-trip")
    check(np.allclose(np.array(imported.matrix_world), np.eye(4), atol=1.e-5), "FBX transform")
    bpy.data.objects.remove(imported, do_unlink=True)
    bpy.ops.outliner.orphans_purge(do_recursive=True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    return summary


def setup_studio(scene):
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 112
    scene.cycles.max_bounces = 3
    scene.cycles.use_denoising = False
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.adaptive_threshold = .035
    scene.view_settings.view_transform = 'Standard'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.resolution_x = scene.render.resolution_y = 768
    scene.render.resolution_percentage = 100
    scene.world = bpy.data.worlds.new("Soft studio")
    scene.world.use_nodes = True
    sky = scene.world.node_tree.nodes.get("Background")
    sky.inputs["Color"].default_value = rgb("E8F3F5")
    sky.inputs["Strength"].default_value = .45
    bpy.ops.object.camera_add(location=(0., -1.6, -.023), rotation=(pi*.5, 0., 0.))
    scene.camera = bpy.context.object
    scene.camera.data.type = 'ORTHO'
    scene.camera.data.ortho_scale = .36
    scene.camera.data.clip_start = .01

    for pos, power, size, color in (
            ((-.35, -.65, .72), 11., .74, "FFF1E2"),
            ((.53, -.54, .17), 5., .70, "DFECFF"),
            ((.05, .29, .59), 17., .7, "FFF1E2")):
        bpy.ops.object.light_add(type='AREA', location=pos)
        light = bpy.context.object
        light.data.shape = 'DISK'
        light.data.size = size
        light.data.energy = power*.57
        light.data.color = rgb(color)[:3]
        light.rotation_euler = (-light.location).to_track_quat('-Z', 'Y').to_euler()


def graphic(obj, color):
    mat = bpy.data.materials.new("Preview")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    emission = nodes.new("ShaderNodeEmission")
    emission.inputs["Color"].default_value = rgb(color)
    mat.node_tree.links.new(emission.outputs[0], nodes.get("Material Output").inputs["Surface"])
    obj.data.materials.append(mat)
    obj.visible_diffuse = obj.visible_glossy = obj.visible_shadow = False


def label(x, z, size, text, color, align="CENTER"):
    bpy.ops.object.text_add(location=(x, -.25, z), rotation=(pi/2, 0., 0.))
    obj = bpy.context.object
    obj.data.body = text
    obj.data.align_x = align
    obj.data.align_y = "CENTER"
    obj.data.size = size
    graphic(obj, color)


def preview(scene, obj, path):
    scene.render.resolution_x, scene.render.resolution_y = 1280, 800
    scene.camera.data.ortho_scale = .74
    bpy.ops.mesh.primitive_plane_add(size=1., location=(0., .21, 0.), rotation=(pi/2, 0., 0.))
    graphic(bpy.context.object, "F6FAF7")
    label(-.339, .166, .022, "M10   /   Face motion", "15323B", "LEFT")
    label(.339, .166, .012, "SYNTHETIC INPUT     +     5 CHANNELS", "0C6664", "RIGHT")
    for x, caption, subtitle, color, weights in (
        (-.236, "Neutral", "Basis", "D2EAE6", NEUTRAL),
        (0., "Open mouth", "JawOpen", "F8DFB7", (1., 0., 0., 0., 0.)),
        (.236, "Left smile and brow", "SmileLeft  +  BrowLeft", "CFE3F6", (0., 1., 0., 1., 0.))):
        if x:
            bust = obj.copy()
            bust.data = obj.data.copy()
            bpy.context.collection.objects.link(bust)
        else:
            bust = obj
        bust.location.x = x
        for channel, weight in zip(CHANNELS, weights):
            bust.data.shape_keys.key_blocks[channel].value = weight
        bpy.ops.mesh.primitive_circle_add(vertices=96, radius=.112, fill_type='NGON',
                                         location=(x, .18, -.013), rotation=(pi/2, 0., 0.))
        graphic(bpy.context.object, color)
        label(x, -.196, .020, caption, "15323B")
        label(x, -.218, .013, subtitle, "126768")
    scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)


def build():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--no-render", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    directory = args.output.resolve()
    directory.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    scene = bpy.context.scene
    scene.unit_settings.system = 'METRIC'
    obj = Sculpt().make()
    metrics = validate(obj)
    returned = export_and_verify(obj, directory/"M10Face.fbx")
    check(metrics == returned, "Changed on round-trip")
    setup_studio(scene)
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.wm.save_as_mainfile(filepath=str(directory/"M10Face.blend"), compress=True)
    if not args.no_render:
        preview(scene, obj, directory/"M10Face.png")
    metrics.update(blender=bpy.app.version_string, source="procedural", fbx_round_trip=True,
                   fbx_tolerance_m=1.e-6, preview_rendered=not args.no_render)
    report = json.dumps(metrics, indent=2, sort_keys=True)
    (directory/"M10Face.json").write_text(report+"\n", encoding="utf-8")
    print(report)


if __name__ == "__main__":
    build()
