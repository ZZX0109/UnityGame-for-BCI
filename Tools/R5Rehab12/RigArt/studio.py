"""Build and light the editable comparison studies, with no external assets."""

from math import radians
import bpy
from mathutils import Vector as V
from shapes import Asset, material, srgb


def scene_setup():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.unit_settings.system = "METRIC"
    sc.render.engine = "CYCLES"
    sc.cycles.samples = 28
    sc.cycles.use_denoising = False
    sc.cycles.max_bounces = 3
    sc.cycles.diffuse_bounces = 2
    sc.cycles.seed = 1937
    sc.render.resolution_percentage = 100
    sc.render.resolution_x = 1500
    sc.render.resolution_y = 950
    sc.render.fps = 24
    sc.frame_start = 1
    sc.frame_end = 49
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGB"
    sc.render.threads_mode = "FIXED"
    sc.render.threads = 2
    sc.world = bpy.data.worlds.new("Daylight")
    sc.world.use_nodes = True
    node = sc.world.node_tree.nodes["Background"]
    node.inputs["Color"].default_value = srgb("E0F2FF")
    node.inputs["Strength"].default_value = 0.39
    sc.view_settings.view_transform = "AgX"
    sc.view_settings.look = "AgX - Medium High Contrast"
    bpy.context.preferences.filepaths.save_version = 0
    return sc


def point(obj, target):
    obj.rotation_euler = (V(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def camera(title, location, target, width):
    data = bpy.data.cameras.new(title)
    cam = bpy.data.objects.new(title, data)
    bpy.context.collection.objects.link(cam)
    cam.location = location
    point(cam, target)
    data.type = "ORTHO"
    data.ortho_scale = width
    data.clip_start = 0.001
    bpy.context.scene.camera = cam
    return cam


def area(name, c, target, radius, watts, color):
    data = bpy.data.lights.new(name, "AREA")
    data.shape = "DISK"
    data.energy = watts
    data.size = radius
    data.color = srgb(color)[:3]
    obj = bpy.data.objects.new(name, data)
    bpy.context.collection.objects.link(obj)
    obj.location = c
    point(obj, target)


def text(label, loc, size, tint="navy", align="CENTER"):
    data = bpy.data.curves.new(label, "FONT")
    data.body = label
    data.align_x = align
    data.align_y = "CENTER"
    data.size = size * 0.001
    data.extrude = 0.00008
    data.bevel_depth = 0.00002
    data.space_character = 1.23
    data.materials.append(material(tint))
    obj = bpy.data.objects.new(label, data)
    obj.location = V(loc) * 0.001
    bpy.context.collection.objects.link(obj)
    return obj


def position(asset, pos, angle=0, roll=0):
    obj = asset.rig or asset.mesh
    obj.location = V(pos) * 0.001
    obj.rotation_euler = (0, radians(roll), radians(angle))


def hand_display(assets, postures=False):
    xx = (-203, 0, 203)
    for i, asset in enumerate(assets):
        if postures:
            position(asset, (xx[i] - 18, -28, 110), -3, -54)
        else:
            position(
                asset, (xx[i], 5 if i == 2 else -33, 55 if i == 2 else 114), -7 if i != 2 else 0, -15
            )
    base = Asset("Plinths")
    for i, x in enumerate(xx):
        base.box((x, 25, -15), (187, 344, 22), "teal" if i == 1 else "steel", 0.21, 32)
        base.box((x, 25, -6), (185, 342, 14), "pale" if i == 1 else "white", 0.2, 32)
        base.box((x - 60, -106, 1.6), (14, 3, 1), "coral" if i == 0 else "jade", 0.4)
        for k in range(9):
            h = 12 if k % 4 == 0 else 5
            base.box((x - 75 + h * 0.5, 136 - k * 19, 1.35), (h, 0.9, 0.65), "silver")
        name = (
            ("HUMAN", "BIONIC", "GRIPPER")[i] if not postures else ("OPEN", "FLEX  1/2", "FLEX  1/1")[i]
        )
        text(("0" + str(i + 1) + "    " + name), (x - 46, -106, 1.9), 10.6, "ink", "LEFT")
    base.box((0, 0, -52), (2000, 2000, 40), "navy")
    base.finish()
    camera("Study", (0.082, -0.75, 1.92), (0, 0.029, 0), 0.70)
    area("Softbox", (-0.39, -0.22, 0.71), (0, 0, 0), 0.43, 6.5, "FFF4DA")
    area("Sky", (0.35, 0.18, 0.39), (0, 0, 0), 0.38, 2.1, "CEEEFF")
    area("Edge", (-0.06, 0.54, 0.28), (0, 0, 0.03), 0.29, 2.5, "FFFCE5")


def save_scene(path):
    bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True, check_existing=False)


def render(path, quick):
    sc = bpy.context.scene
    sc.render.filepath = str(path)
    if quick:
        sc.render.resolution_percentage = 56
        sc.cycles.samples = 4
    bpy.ops.render.render(write_still=True)
