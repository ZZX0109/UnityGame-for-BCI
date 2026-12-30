"""Same-stage comparison of LL01 legacy, two Ara references, and H02.
Run in Blender 5.2 with -- <evidence-root> Female|Male front|face|angle|back|left|right
Optional --draft is for a low-cost internal visual review.
No simulation or export of naked characters. Input blends are never saved.
"""
import bpy
import math
from mathutils import Vector
import sys
from pathlib import Path
import argparse
import json
import hashlib

args = argparse.ArgumentParser()
args.add_argument("evidence", type=Path)
args.add_argument("sex", choices=["Female","Male"])
args.add_argument("view", choices=["front","face","angle","back","left","right"])
args.add_argument("--draft", action="store_true")
args.add_argument("--cpu", action="store_true")
args.add_argument("--round", type=int, choices=(6,7),
                  help="Load a frozen review round. Round 6 uses the original output folder.")
args.add_argument("--full-body-series", action="store_true",
                  help="Starting at front, reuse the loaded scene for all five full-body views.")
args.add_argument("--samples", type=int, default=24)
options = args.parse_args(sys.argv[sys.argv.index("--")+1:])
if options.full_body_series and options.view != "front":
    args.error("--full-body-series requires the front view")
turns = dict(front=0,back=180,angle=45,face=0,left=-90,right=90)
positions = []
here = Path(__file__).resolve().parents[3]
evidence = options.evidence.resolve()
folder = evidence/"Ara"
source = evidence/("round"+str(options.round) if options.round else "source")
suffix = str(options.round) if options.round == 7 else ""
name = options.sex
face = options.view == "face"
legacy = "Iris" if name == "Female" else "Atlas"
files = [
    (legacy.upper(),here/"ArtSource"/"UnifiedHuman"/(legacy+".blend")),
    ("ARA   "+name[0]+"1",folder/("Ara_"+name[0]+"1.glb")),
    ("ARA   "+name[0]+"2",folder/("Ara_"+name[0]+"2.glb")),
    ("H02   "+name.upper(),source/(name+".blend"))
]
out = folder/(("preview" if options.draft else "comparison")+suffix)
out.mkdir(exist_ok=True)
stem = name+"-"+options.view
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 5 if options.draft else options.samples
scene.cycles.max_bounces = 5
scene.cycles.diffuse_bounces = 2
scene.cycles.glossy_bounces = 2
scene.cycles.transparent_max_bounces = 16
scene.cycles.use_denoising = True
scene.cycles.seed = 1724
if not options.cpu:
    pref = bpy.context.preferences.addons["cycles"].preferences
    for backend in ("OPTIX", "CUDA"):
        try:
            pref.compute_device_type = backend
            pref.get_devices()
        except (TypeError,ValueError,RuntimeError):
            continue
        devices = [d for d in pref.devices if d.type == backend]
        if devices:
            for d in pref.devices:
                d.use = d.type == backend
            scene.cycles.device = "GPU"
            print("Using",backend,devices[0].name)
            break

scene.view_settings.view_transform = 'AgX'
scene.view_settings.look = 'AgX - Medium High Contrast'
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGB"
scene.render.film_transparent = False
scene.render.resolution_percentage = 100
scene.render.filepath = str(out / (stem+".png"))
scene.world = bpy.data.worlds.new("Daylight")
scene.world.use_nodes = True
bg = scene.world.node_tree.nodes.get("Background")
bg.inputs["Strength"].default_value = .68
bg.inputs["Color"].default_value = (.72,.80,.87,1)
w, h = (2.08,.48) if face else (5.40,2.36)
pixel_w = 1440 if options.draft else (3200 if face else 2800)
scene.render.resolution_x = pixel_w
scene.render.resolution_y = round(h * pixel_w / w)


def sun(key, position, color, energy, radius):
    light = bpy.data.lights.new(key,'SUN')
    light.energy, light.color, light.angle = energy, color, math.radians(radius)
    obj = bpy.data.objects.new(key,light)
    scene.collection.objects.link(obj)
    obj.location = position
    obj.rotation_euler = (-Vector(position)).to_track_quat('-Z','Y').to_euler()


sun("Key",(-3,-5,4),(1,.909,.825),2.15,32)
sun("Fill",(4,-3,1),(.78,.89,1),.8,35)
sun("Rim",(2,3,4),(.9,.96,1),1.48,20)
bpy.ops.mesh.primitive_plane_add(size=100,location=(0,0,-.0002))
plane = bpy.context.object
mat = bpy.data.materials.new("Neutral floor")
mat.diffuse_color = (.39,.44,.48,1)
plane.data.materials.append(mat)
camera = bpy.data.cameras.new("Orthographic")
camera.type = "ORTHO"
camera.ortho_scale = w
eye = bpy.data.objects.new("Camera",camera)
scene.collection.objects.link(eye)
scene.camera = eye
z = 1.54 if face else .93
eye.location = (0,-8,z+(.0 if face else .48))
eye.rotation_euler = (Vector((0,0,z))-eye.location).to_track_quat('-Z','Y').to_euler()

def flat(label, color):
    m = bpy.data.materials.new(label)
    m.use_nodes = True
    t = m.node_tree
    shader = t.nodes.new("ShaderNodeEmission")
    shader.inputs["Color"].default_value = (*color,1)
    t.links.new(shader.outputs[0],t.nodes.get("Material Output").inputs["Surface"])
    return m


dark = flat("Slate",(.024,.044,.058))
light = flat("Ivory",(.89,.90,.88))
mint = flat("Seafoam",(.23,.77,.62))


def overlay(data,x,y,depth,mat):
    obj = bpy.data.objects.new("Caption",data)
    scene.collection.objects.link(obj)
    obj.parent = eye
    obj.location = (x,y,depth)
    obj.visible_shadow = obj.visible_diffuse = obj.visible_glossy = False
    obj.visible_transmission = obj.visible_volume_scatter = False
    data.materials.append(mat)


def box(x, y, width, height, mat, depth=-1.02):
    mesh = bpy.data.meshes.new("Panel")
    a, b = width/2, height/2
    mesh.from_pydata([(-a,-b,0),(a,-b,0),(a,b,0),(-a,b,0)],[],[(0,1,2,3)])
    overlay(mesh,x,y,depth,mat)


def caption(x,y,text,size,mat,align="CENTER"):
    data = bpy.data.curves.new("Label","FONT")
    data.body, data.align_x, data.align_y = text, align, "CENTER"
    data.font = font
    data.size = size
    overlay(data,x,y,-1,mat)
    return data


def plausible_source(idx, objects):
    meshes = [o for o in objects if o.type=="MESH" and not o.hide_render]
    materials = {m.name.split(".")[0] for o in meshes for m in o.data.materials if m}
    if idx == 0:
        assert {"Jersey","Compression"} <= materials
    elif idx in (1,2):
        assert "Loose shorts fabric" in materials and {"Tank top","Oversized tee"} & materials
    else:
        names = [o.name for o in meshes]
        assert all(any(x.startswith(prefix) for x in names)
                   for prefix in ("Body_LOD0","Shirt_LOD0","Shorts_LOD0"))
    # Refuse to render any asset whose upper or lower garment has vanished.
    for part in (["Jersey","Compression"] if idx==0 else
                 ["Loose shorts fabric",("Tank top" if idx==2 else "Oversized tee")]
                 if idx<3 else [name+"Shirt","Shorts"]):
        count = sum(sum(p.material_index==i for p in obj.data.polygons)
                    for obj in meshes for i,m in enumerate(obj.data.materials)
                    if m and m.name.split(".")[0]==part)
        assert count>40,(idx,part,count)
    return meshes


def load(idx,path):
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    old = set(bpy.data.objects)
    if path.suffix == ".glb":
        bpy.ops.import_scene.gltf(filepath=str(path), import_pack_images=True)
    else:
        with bpy.data.libraries.load(str(path),link=False) as (src,dst):
            dst.objects = list(src.objects)
        for o in dst.objects:
            if o and o.type in {"MESH","ARMATURE","EMPTY","CURVE"}:
                scene.collection.objects.link(o)
    bpy.context.view_layer.update()
    objs = [o for o in scene.objects if o not in old]
    for obj in objs:
        # Blender's glTF importer uses a hidden 2 m unit sphere as a bone widget.
        if path.suffix == ".glb" and obj.name.startswith("Icosphere"):
            obj.hide_render = True
    meshes = plausible_source(idx,objs)
    fibres = [obj for obj in objs if obj.type == "CURVE" and not obj.hide_render
              and obj.name.startswith("Detail fibres")]
    if idx == 3:
        assert len(fibres) == 1 and len(fibres[0].data.splines) > 0, "H02 detail fibres missing"
        assert fibres[0].data.bevel_depth > 0
    for obj in objs:
        if obj.type != "MESH":
            continue
        if obj.data.shape_keys:
            for key in obj.data.shape_keys.key_blocks:
                key.value = 0.0
        if obj not in meshes:
            continue
        if idx == 0:
            # f4c68351 kept colours on the legacy display material only. Assign
            # the same linear colour to its render shader on this temporary copy.
            for m in obj.data.materials:
                bs = m.node_tree.nodes.get("Principled BSDF")
                assert bs and not bs.inputs["Base Color"].is_linked
                bs.inputs["Base Color"].default_value = m.diffuse_color
                bs.inputs["Roughness"].default_value = m.roughness
    if idx == 3:
        body, = [m for m in meshes if m.name.startswith("Body_LOD0")]
        assert any(m.type=="MASK" and m.show_render for m in body.modifiers), "Missing clothing mask"
    root = bpy.data.objects.new("Position",None)
    scene.collection.objects.link(root)
    for o in objs:
        if o.parent is None:
            world = o.matrix_world.copy()
            o.parent = root
            o.matrix_world = world
    bpy.context.view_layer.update()
    dep = bpy.context.evaluated_depsgraph_get()
    front = []
    bounds = []
    for obj in meshes:
        eo = obj.evaluated_get(dep)
        print("mesh",idx,obj.name,min((eo.matrix_world @ Vector(c)).z for c in eo.bound_box),max((eo.matrix_world @ Vector(c)).z for c in eo.bound_box),flush=True)
        for c in eo.bound_box:
            bounds.append(eo.matrix_world @ Vector(c))
        for i,m in enumerate(obj.data.materials):
            if m and m.name.split(".")[0] in {"Eyes","Iris","Sclera",name+"Iris"}:
                front.extend(obj.matrix_world @ f.center for f in obj.data.polygons
                             if f.material_index==i and (obj.matrix_world @ f.center).z>1.1)
    assert front, (idx,"eye anchor absent")
    center = sum(front,Vector())/len(front)
    minimum, maximum = min(c.z for c in bounds),max(c.z for c in bounds)
    height = maximum-minimum
    assert 1.35<height<2.05, (idx,height,[a.name for a in meshes])
    # Facing -Y, anatomical left is +X. Rotate +X to face the camera.
    turn = math.radians(turns[options.view])
    x = w*((idx+.5)/4-.5)
    root.rotation_euler.z = turn
    positions.append(root)
    root.location = Vector((x-center.x if face else x, -center.y if face else 0,
                            1.55-center.z if face else -minimum))
    assert digest == hashlib.sha256(path.read_bytes()).hexdigest(), "Source changed during import"
    return {"label":files[idx][0], "file":path.name,"sha256":digest,
            "yawDegrees":math.degrees(turn), "offsetM":list(root.location),
            "heightWithHairM":round(height,4),"eyeHeightM":round(center.z-minimum,4),
            "sourceHairSplines":sum(len(obj.data.splines) for obj in fibres),
            "objects":[obj.name for obj in meshes+fibres]}


font_file = Path(bpy.utils.system_resource('DATAFILES'))/"fonts"/"Inter.woff2"
font = bpy.data.fonts.load(str(font_file)) if font_file.exists() else bpy.data.fonts["Bfont Regular"]
people = [load(i,path) for i,(_,path) in enumerate(files)]
bar = w * .027
box(0,h/2-bar*.45,w*1.01,bar*1.10,dark)
box(0,-h/2+bar*.45,w*1.01,bar*1.10,dark)
caption(-w*.482,h/2-bar/2, "LL01   /   H02       "+name.upper(), w*.014,mint,"LEFT")
view_title = caption(w*.482,h/2-bar/2, options.view.upper()+"    /    NEUTRAL LIGHT",w*.013,light,"RIGHT")
for i,item in enumerate(people):
    x = w*((i+.5)/4-.5)
    caption(x,-h/2+bar/2,item["label"],w*.014,mint if i == 3 else light)
    if i>0:
        box(x-w*.125,0,w*.00062,h-2*bar,light)
views = ("front","angle","back","left","right") if options.full_body_series else (options.view,)
scene.render.use_persistent_data = options.full_body_series
for view in views:
    stem = name+"-"+view
    for slot, who in zip(positions,people):
        slot.rotation_euler.z = math.radians(turns[view])
        who["yawDegrees"] = turns[view]
    view_title.body = view.upper()+"    /    NEUTRAL LIGHT"
    bpy.context.view_layer.update()
    scene.render.filepath = str(out/(stem+".png"))
    bpy.ops.render.render(write_still=True)
    for (_,path), who in zip(files,people):
        assert hashlib.sha256(path.read_bytes()).hexdigest() == who["sha256"], "Source changed during render"
    (out/(stem+".json")).write_text(json.dumps({
        "pngSHA256":hashlib.sha256((out/(stem+".png")).read_bytes()).hexdigest(),
        "sourceDirectory":source.name,
        "blender":bpy.app.version_string, "engine":"Cycles", "samples":scene.cycles.samples,
        "resolution":[scene.render.resolution_x,scene.render.resolution_y],
        "cameraWorld":[list(r) for r in eye.matrix_world], "projection":camera.type,
        "look":scene.view_settings.look, "transform":scene.view_settings.view_transform,
        "neutralShapeKeys":True,
        "lights":[{"name":o.name,"type":o.data.type,"position":list(o.location),
                   "angularSizeRadians":o.data.angle,"strength":o.data.energy,
                   "colorLinear":list(o.data.color)} for o in scene.objects if o.type=="LIGHT"],
        "heightM":h,"widthM":w,"view":view,"subjects":people
    },indent=2),encoding="utf-8")
