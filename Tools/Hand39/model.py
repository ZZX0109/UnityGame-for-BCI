"""Blender background build. Source is the verified OBJ in metres, converted once by cad.py."""
import bpy,sys,math,struct,json
from pathlib import Path
from mathutils import Vector,Quaternion
sys.path.insert(0,str(Path(__file__).parent))
from cad import parts,np
root=Path(__file__).resolve().parents[2]
art=root/'Assets/VirtualHand/Experiments/R6/Resources'
folder=Path(sys.argv[-1]).resolve()
out=folder/'Fit' if (folder/'Fit/chains.json').exists() else folder/'M0'
scene=bpy.context.scene
bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
scene.unit_settings.system='METRIC'
scene.unit_settings.length_unit='MILLIMETERS'
scene.render.engine='BLENDER_WORKBENCH'
scene.render.resolution_percentage=100
scene.render.resolution_x=980;scene.render.resolution_y=1100
sh=scene.display.shading
sh.light='STUDIO';sh.color_type='MATERIAL';sh.show_cavity=True;sh.cavity_type='BOTH'
sh.show_object_outline=True;sh.show_shadows=True
scene.world=bpy.data.worlds.new('Studio');scene.world.color=(.012,.022,.045)
def coll(name,off=False):
    group=bpy.data.collections.new(name);scene.collection.children.link(group)
    group.hide_viewport=group.hide_render=off
    return group
def mesh(name,v,f,where,color):
    obj=bpy.data.objects.new(name,bpy.data.meshes.new(name))
    obj.data.from_pydata(v.tolist(),[],f.tolist())
    obj.data.update();where.objects.link(obj)
    m=bpy.data.materials.get(str(color)) or bpy.data.materials.new(str(color))
    m.diffuse_color=(*color,1);obj.data.materials.append(m)
    return obj
original=coll('01 Source 39 · m')
axes=coll('02 Fitted joint axes',True)
human=coll('03 Elena visual reference',True)
p=parts(folder/'Source/Model/hand_assembly_m.obj')
defs=json.loads((out/'chains.json').read_text())
colors=[(.73,.82,.87),(.012,.32,.43),(.39,.5,.65),(.86,.48,.08),(.12,.16,.22)]
def style(i):
    for g in defs:
        if i in g['ids']:return colors[[0,1,2,2,3,0,1][g['ids'].index(i)]]
    return colors[3 if i in (34,36,38) else 4 if i in (3,31,37) else 0]
for i,(v,f) in p.items():mesh('H39_%02d.source'%i,v*.001,f,original,style(i))
for g in defs:
    for label,(y,z) in zip('PQBCDEFGHI',g['points']):
        a=bpy.data.objects.new('H39_%02d.'%g['ids'][1]+label,None);axes.objects.link(a)
        a.empty_display_type='ARROWS';a.empty_display_size=.009
        a.rotation_euler[1]=math.radians(g['yaw'])
        a.location=a.rotation_euler.to_quaternion()@Vector((g['lateral']*.001,y*.001,-z*.001))
for lod in [0,1,2]:
    lodcol=coll(['04 Adapted desktop','05 Near','06 Far'][lod],True)
    stream=(art/('H39L'+str(lod)+'.bytes')).open('rb')
    _,n,k=struct.unpack('<3i',stream.read(12));stream.read(n*116)
    for part in range(k):
        i,nv,nf=struct.unpack('<3i',stream.read(12))
        v=np.frombuffer(stream.read(nv*12),'<f4').reshape(-1,3).copy()
        f=np.frombuffer(stream.read(nf*12),'<i4').reshape(-1,3)[:,::-1]
        v[:,2]*=-1
        for g in defs:
            if i in g['ids']:
                v[:,0]+=g['lateral']*.001
                v=v@np.array(Quaternion((0,1,0),math.radians(g['yaw'])).to_matrix()).T
        if i>=32:v+=p[i][0].mean(0)*.001
        mesh('H39_%02d.L%d'%(i,lod),v,f,lodcol,style(i))
raw=(folder/'Ref/skin0.bin').read_bytes();count=struct.unpack_from('<i',raw)[0]
v=np.frombuffer(raw,dtype='<f4',offset=4,count=count*3).reshape((-1,3))
f=np.frombuffer(raw,dtype='<i4',offset=4+count*12).reshape((-1,3))
mesh('Elena · independent neutral',(v-[.007,.022,.053])*[1,1,-1],f[:,::-1],human,(.65,.38,.22))
cam=bpy.data.objects.new('100 mm survey',bpy.data.cameras.new('B39 Survey'));scene.collection.objects.link(cam)
cam.data.type='ORTHO';cam.data.ortho_scale=.395;cam.data.clip_start=.001;scene.camera=cam
scale=coll('100 mm scale · 10 mm divisions')
boxes=[]
for i in range(10):
    bpy.ops.mesh.primitive_cube_add(size=1)
    ob=bpy.context.object;ob.name='10mm.%02d'%i
    ob.dimensions=(.01,.003,.002)
    scene.collection.objects.unlink(ob);scale.objects.link(ob)
    mat=bpy.data.materials.new('Metre');mat.diffuse_color=(.04,.86,.82,1) if i%2 else (.94,.95,.96,1)
    ob.data.materials.append(mat);boxes.append(ob)
for i,direction in enumerate([(0,1,0),(0,-1,0),(-1,0,0),(1,0,0)]):
    d=Vector(direction);focus=Vector((0,-.018,.024))
    cam.location=focus+d*.6
    cam.rotation_euler=(-d).to_track_quat('-Z','Y').to_euler()
    for j,ob in enumerate(boxes):
        ob.location=focus+cam.rotation_euler.to_quaternion()@Vector(((j-4.5)*.01,-.172,.17))
        ob.rotation_euler=cam.rotation_euler
    scene.render.filepath=str(out/('cad-%d.png'%i));bpy.ops.render.render(write_still=True)
bpy.ops.wm.save_as_mainfile(filepath=str(out/'Hand39.blend'))
