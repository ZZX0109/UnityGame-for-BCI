import bpy,math,sys,hashlib
from pathlib import Path
from mathutils import Vector
base=Path(__file__).resolve().parents[3]/'LL01-H02-Evidence'
args=sys.argv[sys.argv.index('--')+1:]
name=args[0]
bpy.ops.wm.open_mainfile(filepath=str(base/'source'/(name+'.blend')))
sc=bpy.context.scene
sc.render.engine='CYCLES'
sc.cycles.samples=32 if 'room' in args else 12 if 'proof' in args else 5
sc.cycles.use_denoising=True
sc.cycles.max_bounces=4
sc.render.image_settings.file_format='PNG'
prefs=bpy.context.preferences.addons['cycles'].preferences
for tech in ('OPTIX','CUDA'):
    try:
        prefs.compute_device_type=tech;prefs.get_devices()
        devs=[d for d in prefs.devices if d.type==tech]
        if devs:
            for d in prefs.devices:d.use=d.type==tech
            sc.cycles.device='GPU'
            print('Rendering',devs[0].name);break
    except Exception:pass
sc.world=bpy.data.worlds.new('Studio')
sc.world.color=(.49,.535,.62)
sc.view_settings.view_transform='AgX'
sc.view_settings.look='AgX - Medium High Contrast'
sc.view_settings.exposure=-.64
def light(loc,power,color,size):
    bpy.ops.object.light_add(type='AREA',location=loc)
    o=bpy.context.object;o.data.energy=power;o.data.color=color;o.data.shape='DISK';o.data.size=size
    o.rotation_euler=(Vector((0,0,1.3))-o.location).to_track_quat('-Z','Y').to_euler()
if 'room' in args:
    # Poly Haven Small Empty Room 1, CC0. An external survey light, never packed in the asset.
    hdri=Path(args[args.index('room')+1]).resolve()
    if hashlib.sha256(hdri.read_bytes()).hexdigest()!='274262c219cfa2af7a3a0126aa8791479d54fc21bd97c1d1c2200704ced67f30':
        raise ValueError('Unexpected HDR version')
    sc.world.use_nodes=True
    nt=sc.world.node_tree
    tex=nt.nodes.new('ShaderNodeTexEnvironment')
    tex.image=bpy.data.images.load(str(hdri))
    bg=nt.nodes.get('Background')
    nt.links.new(tex.outputs[0],bg.inputs[0])
    bg.inputs[1].default_value=1.0
    modes=args[1:args.index('room')]
else:
    light((-1.7,-2.3,3.35),230,(1,.91,.81),1.7)
    light((2.8,-1.1,2.1),103,(.76,.87,1),2)
    light((1.55,1.6,3.05),227,(1,.92,.76),1.5)
    modes=args[1:]
bpy.ops.mesh.primitive_plane_add(size=100,location=(0,0,-.001))
ground=bpy.context.object
mat=bpy.data.materials.new('Floor');mat.diffuse_color=(.32,.36,.39,1);ground.data.materials.append(mat)
bpy.ops.object.camera_add()
cam=bpy.context.object
sc.camera=cam
height=1.65 if name=='Female' else 1.76
for mode in modes:
    if mode=='proof':continue
    if mode in ('face','side','detail'):
        target=Vector((0,.002,height-.107))
        cam.location=target+Vector((.13 if mode=='face' else .62 if mode=='side' else 0,-.787 if mode!='side' else -.28,.004))
        cam.data.lens=82
        sc.render.resolution_x=680;sc.render.resolution_y=760
    else:
        target=Vector((0,.012,.89))
        cam.location=target+Vector((0,4.75 if mode=='back' else -4.75,.105))
        cam.data.lens=83
        sc.render.resolution_x=760;sc.render.resolution_y=1050
    cam.rotation_euler=(target-cam.location).to_track_quat('-Z','Y').to_euler()
    sc.render.filepath=str(base/(name+'-'+mode+('-room' if 'room' in args else '')+'.png'))
    bpy.ops.render.render(write_still=True)
