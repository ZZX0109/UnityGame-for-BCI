"""Render the actual E50 Unity GLB with Cycles. No changes to the GLB or mesh.

blender -b --factory-startup --python-exit-code 1 -P render_studio.py -- E50.glb chair.png
For a quick review append --size 720 --samples 8. Angles are in degrees.
"""
import argparse
import math
from pathlib import Path
import sys

import bpy
from mathutils import Vector


def run_args():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("glb", type=Path)
    cli.add_argument("png", type=Path)
    cli.add_argument("--size", type=int, default=1800)
    cli.add_argument("--samples", type=int, default=48)
    cli.add_argument("--device", choices=["auto", "cpu"], default="auto")
    cli.add_argument("--azimuth", type=float, default=37)
    cli.add_argument("--elevation", type=float, default=20)
    cli.add_argument("--lens", type=float, default=75)
    cli.add_argument("--exposure", type=float, default=-.45)
    a = cli.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not a.glb.is_file() or a.glb.suffix.lower() != ".glb":
        cli.error("Provide an existing GLB from the E50 Unity export.")
    if a.png.suffix.lower() != ".png" or a.png.exists():
        cli.error("Choose a new .png path.")
    if min(a.samples, a.size, a.lens) <= 0:
        cli.error("Samples, size and lens must be positive.")
    a.png.resolve().parent.mkdir(parents=True, exist_ok=True)
    return a


def render_settings(s, a):
    s.render.engine = "CYCLES"
    s.cycles.device = "CPU"
    if a.device == "auto":
        prefs = bpy.context.preferences.addons["cycles"].preferences
        for driver in ("OPTIX", "CUDA", "HIP", "METAL"):
            try:
                prefs.compute_device_type = driver
                prefs.refresh_devices()
            except (TypeError, RuntimeError):
                continue
            if any(d.type == driver for d in prefs.devices):
                for dev in prefs.devices:
                    dev.use = dev.type == driver
                s.cycles.device = "GPU"
                print("Cycles backend:", driver)
                break
    s.cycles.seed = 37
    s.cycles.samples = a.samples
    s.cycles.max_bounces = 6
    s.cycles.diffuse_bounces = 3
    s.cycles.glossy_bounces = 4
    s.cycles.sample_clamp_indirect = 8.0
    s.cycles.use_denoising = True
    s.cycles.use_adaptive_sampling = True
    s.cycles.adaptive_threshold = 0.018
    s.render.resolution_x = s.render.resolution_y = a.size
    s.render.resolution_percentage = 100
    s.render.image_settings.file_format = "PNG"
    s.render.image_settings.color_mode = "RGB"
    s.render.filepath = str(a.png.resolve())
    s.view_settings.view_transform = "AgX"
    s.view_settings.look = "AgX - Medium High Contrast"
    s.view_settings.exposure = a.exposure


def surf(node_name, tree, x, y, **values):
    node = tree.nodes.new("ShaderNode" + node_name)
    node.location = (x, y)
    for key, val in values.items():
        node.inputs[key.replace("_", " ")].default_value = val
    return node


def finish(material, kind, channel):
    """Preserve linear glTF albedo. Only the microtexture and optical finish vary."""
    tree = material.node_tree
    tree.nodes.clear()
    wire = tree.links.new
    output = surf("OutputMaterial", tree, 560, 160)
    bsdf = surf("BsdfPrincipled", tree, 240, 160)
    wire(bsdf.outputs[0], output.inputs[0])
    vc = surf("VertexColor", tree, -200, 340)
    vc.layer_name = channel
    wire(vc.outputs["Color"], bsdf.inputs["Base Color"])
    # Metallic, roughness, clear-coat weight, grain frequency, bump height in metres.
    finishes = {
        "textile": (0, .79, 0, 485, .00055),
        "rubber": (0, .64, 0, 1750, .000072),
        "metal": (.89, .29, .06, 2200, .000013),
        "paint": (.42, .32, .19, 1450, .000019),
        "polymer": (0, .46, .025, 1350, .00005),
        "indicator": (.08, .21, .35, 2000, 0),
    }
    metal, rough, coat, freq, height = finishes[kind]
    bsdf.inputs["Metallic"].default_value = metal
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Coat Weight"].default_value = coat
    bsdf.inputs["Coat Roughness"].default_value = .21
    bsdf.inputs["Specular IOR Level"].default_value = .32 if kind in ("textile", "rubber") else .48
    if kind == "indicator":
        wire(vc.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = .17
        return
    coord = surf("TexCoord", tree, -1190, -60)
    grain = surf("TexNoise", tree, -850, -60, Scale=freq, Detail=2., Roughness=.56)
    wire(coord.outputs["Object"], grain.inputs["Vector"])
    h = grain.outputs[0]
    if kind == "textile":
        bsdf.inputs["Sheen Weight"].default_value = .04
        bsdf.inputs["Sheen Roughness"].default_value = .53
        # A diagonal warp at roughly millimetre pitch, broken up by the grain.
        wave = surf("TexWave", tree, -850, -490, Scale=195, Distortion=.32)
        wave.wave_type = "BANDS"
        wave.bands_direction = "DIAGONAL"
        wire(coord.outputs["Object"], wave.inputs["Vector"])
        mix = surf("MixRGB", tree, -520, -165)
        mix.inputs[0].default_value = .27
        wire(h, mix.inputs[1])
        wire(wave.outputs["Fac"], mix.inputs[2])
        h = mix.outputs["Color"]
        # Individual yarns absorb different amounts of light.
        tint = surf("MixRGB", tree, -200, 540)
        tint.blend_type = "MULTIPLY"
        tint.inputs[0].default_value = .46
        wire(vc.outputs["Color"], tint.inputs[1])
        wire(h, tint.inputs[2])
        wire(tint.outputs["Color"], bsdf.inputs["Base Color"])
    bump = surf("Bump", tree, -200, -180, Strength=.36, Distance=height)
    wire(h, bump.inputs["Height"])
    wire(bump.outputs[0], bsdf.inputs["Normal"])


def coat_model(meshes):
    cache = {}
    for ob in meshes:
        attrs = ob.data.color_attributes
        if not attrs:
            raise RuntimeError("Missing vertex albedo on " + ob.name)
        channel = attrs[0].name
        for slot in ob.material_slots:
            label = slot.material.name.lower()
            if "textile" in label and "rubber" in label:  # V1 combined slot
                label = "textile" if any(w in ob.name.lower() for w in ("seat", "uphol", "pad")) else "rubber"
            if "alloy" in label:
                label = "metal"
            kind = next((word for word in ("textile", "rubber", "metal", "paint", "indicator", "polymer")
                         if word in label), "polymer")
            key = (kind, channel)
            if key not in cache:
                m = bpy.data.materials.new("Studio " + kind)
                if not m.node_tree:
                    m.use_nodes = True
                finish(m, kind, channel)
                cache[key] = m
            slot.material = cache[key]
    print("Surface groups:", sorted(cache))


def aim(ob, target):
    ob.rotation_euler = (target - ob.location).to_track_quat("-Z", "Y").to_euler()


def studio(scene, center, ground, azimuth):
    sky = bpy.data.worlds.new("Neutral surround")
    scene.world = sky
    if not sky.node_tree:
        sky.use_nodes = True
    sky.node_tree.nodes.get("Background").inputs[0].default_value = (.68, .73, .80, 1.)
    sky.node_tree.nodes.get("Background").inputs[1].default_value = .29
    bpy.ops.mesh.primitive_plane_add(size=200, location=(0, 0, ground))
    floor = bpy.data.materials.new("Warm grey cyclorama")
    if not floor.node_tree:
        floor.use_nodes = True
    p = floor.node_tree.nodes.get("Principled BSDF")
    p.inputs["Base Color"].default_value = (.60, .585, .555, 1)
    p.inputs["Roughness"].default_value = .78
    bpy.context.object.data.materials.append(floor)

    def softbox(name, direction, watts, width, height, hue):
        bulb = bpy.data.lights.new(name, "AREA")
        bulb.shape = "RECTANGLE"
        bulb.size, bulb.size_y = width, height
        bulb.energy, bulb.color = watts, hue
        fixture = bpy.data.objects.new(name, bulb)
        scene.collection.objects.link(fixture)
        fixture.location = center + Vector(direction)
        aim(fixture, center)
        return fixture

    softbox("Key", (-1.25, -1.7, 2.25), 215, 1.8, 1.35, (1., .96, .89))
    softbox("Fill", (1.8, -.8, .76), 39, 1.0, 2.0, (.87, .94, 1.))
    softbox("Rim", (.3, 1.65, 1.85), 158, 1.55, 1., (.91, .96, 1.))
    softbox("Strip", (-1.6, .6, .38), 24, .25, 1.5, (1., 1., 1.))
    angle = math.radians(azimuth)
    offset = Vector((5.1 * math.sin(angle), 5.1 * math.cos(angle), 2.3))
    back = softbox("Backdrop", offset, 970, 5.6, 5.6, (1., .96, .91))
    aim(back, back.location - Vector((0., 0., 2.8)))


def frame(scene, a, center, points):
    az, el = map(math.radians, (a.azimuth, a.elevation))
    # Unity mirrors X in the GLB, then Blender maps GLB +Z to -Y.
    ray = Vector((-math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el)))
    bpy.ops.object.camera_add(location=center + ray * 3.)
    cam = scene.camera = bpy.context.object
    cam.data.lens = a.lens
    aim(cam, center)
    bpy.context.view_layer.update()
    # Evaluate the silhouette using vertices, rather than large empty bounding boxes.
    inverse = cam.matrix_world.inverted()
    local = [inverse @ co for co in points]
    for _ in range(4):
        distance = (cam.location - center).length
        den = 3. - distance
        scale = a.lens / cam.data.sensor_width
        x = [v.x * scale / (-v.z - den) for v in local]
        y = [v.y * scale / (-v.z - den) for v in local]
        fill = max(max(x) - min(x), max(y) - min(y))
        cam.location = center + ray * distance * (fill / .838)
    cam.data.shift_x = (max(x) + min(x)) * .5
    cam.data.shift_y = (max(y) + min(y)) * .5
    bpy.context.view_layer.update()


def main():
    a = run_args()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    render_settings(scene, a)
    bpy.ops.import_scene.gltf(filepath=str(a.glb.resolve()))
    bpy.context.view_layer.update()
    meshes = [ob for ob in scene.objects if ob.type == "MESH"]
    points = [ob.matrix_world @ v.co for ob in meshes for v in ob.data.vertices]
    low = Vector(min(co[i] for co in points) for i in range(3))
    high = Vector(max(co[i] for co in points) for i in range(3))
    center = .5 * (low + high)
    print("Model bounds:", low, high)
    coat_model(meshes)
    studio(scene, center, low.z, a.azimuth)
    frame(scene, a, center, points)
    bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    main()
