"""Export the evaluated Unity assembly as editable Blender objects, in metres.
These are display snapshots, never a redistributable source of the Elena skin.
"""
import bpy,sys,struct,re
from pathlib import Path
import numpy as np
from mathutils import Vector
base=Path(sys.argv[-1]).resolve()
out=base/'FinalModel';out.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
scene.unit_settings.system='METRIC'
scene.unit_settings.length_unit='MILLIMETERS'
scene.render.engine='BLENDER_WORKBENCH'
scene.render.resolution_x=1600;scene.render.resolution_y=960;scene.render.resolution_percentage=100
sh=scene.display.shading;sh.light='STUDIO';sh.color_type='MATERIAL';sh.show_cavity=True;sh.cavity_type='BOTH';sh.show_specular_highlight=True
sh.show_shadows=True
def mat(name,rgb):
    m=bpy.data.materials.new(name);m.diffuse_color=(*rgb,1);return m
materials=[mat('Elena proxy',(.69,.37,.227)),mat('Matte',(.75,.81,.86)),mat('Guide',(.014,.31,.34)),mat('Graphite',(.034,.064,.084)),mat('Cable',(.86,.37,.048))]
def group(parent,name):
    c=bpy.data.collections.new(name);parent.children.link(c);return c
def mirror(v):
    return np.stack((v[:,0],v[:,2],v[:,1]),axis=1)
def snapshot(side,frame):
    data=(base/'Short'/f'{side}-{frame:02}-050.geo').read_bytes();k=0
    assembly=group(scene.collection,f'{side} / {frame:03}')
    collections={key:group(assembly,f'{side} {key}') for key in ['Body','A39','CAD','Guides','Targets']}
    while k<len(data):
        n,=struct.unpack_from('<i',data,k);k+=4
        id=data[k:k+n].decode();k+=n
        nv,nf=struct.unpack_from('<ii',data,k);k+=8
        v=mirror(np.frombuffer(data,'<f4',nv*3,k).reshape(-1,3));k+=nv*12
        f=np.frombuffer(data,'<i4',nf*3,k).reshape(-1,3)[:,::-1];k+=nf*12
        keep,inv=np.unique(f,return_inverse=True);v=v[keep];f=inv.reshape(-1,3)
        center=v.mean(0);key='Body' if id.startswith('skin') else 'A39' if id.startswith('A39') else 'CAD' if id.startswith('H39') else 'Targets' if id.startswith('Q39') else 'Guides'
        color=0 if key=='Body' else 4 if 'Cable' in id or 'P8' in id else 3 if any(t in id for t in ('soft','strap','liner','H39_03','acromion','bar','rail')) else 2 if any(t in id for t in ('clasp','wrist','cap','H39_02','H39_24','H39_21','H39_17')) else 1
        m=bpy.data.meshes.new(id);m.from_pydata((v-center).tolist(),[],f.tolist());m.update()
        obj=bpy.data.objects.new(side+' '+id,m);collections[key].objects.link(obj)
        obj.location=center.tolist();m.materials.append(materials[color])
        if key=='Body':m.polygons.foreach_set('use_smooth',np.ones(len(f),dtype='?'))
        obj['Unity ID']=id;obj['Source frame']=frame
    return assembly
for i in [0,11]:
    for side in ['RS','RM','RL','LS','LM','LL']:
        c=snapshot(side,i)
        if i!=0 or side!='RM':c.hide_viewport=c.hide_render=True
bpy.ops.mesh.primitive_cube_add(size=1,location=(.36,.21,.98))
ruler=bpy.context.object;ruler.name='100 mm / X';ruler.dimensions=(.1,.005,.005)
ruler.data.materials.append(materials[4])
bpy.context.view_layer.update()
assert abs(ruler.dimensions.x-.1)<1e-5
print('Arm7 100 mm',ruler.dimensions.x*1000)
cam=bpy.data.objects.new('Side inspection',bpy.data.cameras.new('Arm'));scene.collection.objects.link(cam)
cam.location=(1.45,-.34,1.60)
cam.rotation_euler=(Vector((.353,.15,1.22))-cam.location).to_track_quat('-Z','Y').to_euler()
# Fit the complete visible assembly including fingertips and the ruler.
cam.data.type='ORTHO'
scene.camera=cam
bpy.context.view_layer.update()
inverse=cam.matrix_world.inverted()
coords=[inverse @ (obj.matrix_world @ Vector(corner))
        for obj in bpy.context.view_layer.objects if obj.type=='MESH' and obj.visible_get()
        for corner in obj.bound_box]
if not coords:
    raise RuntimeError('empty review layer')
xmin,xmax=min(p.x for p in coords),max(p.x for p in coords)
ymin,ymax=min(p.y for p in coords),max(p.y for p in coords)
cam.location+=cam.matrix_world.to_quaternion() @ Vector(((xmin+xmax)/2,(ymin+ymax)/2,0))
aspect=scene.render.resolution_x/scene.render.resolution_y
cam.data.ortho_scale=max(xmax-xmin,(ymax-ymin)*aspect)*1.10
scene.render.filepath=str(out/'arm-source.png')
bpy.ops.render.render(write_still=True)
bpy.ops.wm.save_as_mainfile(filepath=str(out/'Arm7Assembly.blend'))
