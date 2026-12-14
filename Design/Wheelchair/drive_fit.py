import bpy as b,numpy as np,json,struct,sys,os
from mathutils import Quaternion
b.ops.wm.read_factory_settings(use_empty=True)
buf=open(sys.argv[-1],'rb').read()
l=struct.unpack_from('<I',buf,12)[0]
g=json.loads(buf[20:20+l])
def acc(i):
 a=g['accessors'][i];v=g['bufferViews'][a['bufferView']]
 size=dict(SCALAR=1,VEC2=2,VEC3=3,VEC4=4,MAT4=16)[a['type']]
 d=np.dtype({5121:'u1',5123:'u2',5125:'u4',5126:'f4'}[a['componentType']])
 return np.ndarray((a['count'],size),d,buf,28+l+v.get('byteOffset',0)+a.get('byteOffset',0),strides=(v.get('byteStride',size*d.itemsize),d.itemsize))
nodes=g['nodes']
skin=g['skins'][0]; anim=g['animations'][0]
ib=acc(skin['inverseBindMatrices']).reshape(-1,4,4).transpose(0,2,1)
def pose(f):
 world={}
 rot={}
 for c in anim['channels']:
    s=anim['samplers'][c['sampler']]; t=acc(s['input'])[:,0]; q=acc(s['output'])
    name=nodes[c['target']['node']]['name']
    frame=next((time for finger,time in [('middle',13.2),('ring',15.7),('pinky',16.8),('index',12.2)] if finger in name),f) if f==12 else f
    rot[c['target']['node']]=[np.interp(frame/24,t,a) for a in q.T]
 def traverse(i,m):
    n=nodes[i]
    a=np.array(n.get('matrix',np.eye(4).flatten())).reshape(4,4).T.copy()
    if 'matrix' not in n:
        a[:3,:3]=np.array(Quaternion(np.roll(rot.get(i,n.get('rotation',[0,0,0,1])),1)).normalized().to_matrix())*n.get('scale',[1]*3)
        a[:3,3]=n.get('translation',[0]*3)
    world[i]=m@a
    for j in n.get('children',[]): traverse(j,world[i])
 traverse(0,np.eye(4))
 mats=np.array([world[i] for i in skin['joints']])@ib
 v=np.einsum('nijk,ni,nk->nj',mats[acc(5)],acc(6),np.c_[acc(0),np.ones(len(acc(0)))])
 return v[:,:3]*100

from pathlib import Path
from mathutils.bvhtree import BVHTree
from mathutils import Vector
out=Path(__file__).resolve().parents[2]/'Assets/Neuralife/Wheelchair/Resources'
b.ops.wm.open_mainfile(filepath=str(Path(__file__).with_name('SeatedStudy.blend')))
scene=b.context.scene
for mat in b.data.materials:
 color=mat.diffuse_color[:]
 mat.use_nodes=True
 bsdf=mat.node_tree.nodes.get("Principled BSDF")
 bsdf.inputs["Base Color"].default_value=color
 bsdf.inputs["Roughness"].default_value=.68
for name in ['JoystickHandle','ControlPanel']:
 o=b.data.objects[name]
 m=o.matrix_world.copy()
 if name=='JoystickHandle':
    o.parent=b.data.objects['WheelchairRoot']
    m.translation.z=.716
 else:m.translation.z-=.013
 o.matrix_world=m
 b.context.view_layer.update()
for name,h,r in [('JoystickBase',.713,.022),('Grip',.799,.0131),('Top',.819,.010),('Stem',.748,.0095)]:
 o=b.data.objects[name]
 m=o.matrix_world.copy()
 m.translation.z=h
 o.matrix_world=m
 o.dimensions=(2*r,2*r,dict(Grip=.041,Top=.004,JoystickBase=.006,Stem=.065)[name])
 b.context.view_layer.update()
def export(name):
 b.ops.export_scene.fbx(filepath=str(out/(name+'.fbx')),object_types={'MESH','EMPTY'},bake_anim=False,apply_scale_options='FBX_SCALE_UNITS',use_selection=True)
b.ops.object.select_all(action='SELECT')
export('RehabChair')
deps=b.context.evaluated_depsgraph_get()
for name in ['JoystickBase','JoystickHandle','Stem','Grip','Top','ControlPanel']:
 o=b.data.objects[name]
 print(name,o.matrix_world.translation[:],o.dimensions[:])
def bvh(o):
 e=o.evaluated_get(deps)
 return BVHTree.FromPolygons([e.matrix_world@p.co for p in e.data.vertices],[p.vertices[:] for p in e.data.polygons])
solids={o.name:bvh(o) for o in scene.objects if o.type=='MESH'}
b.ops.object.select_all(action='DESELECT')
for side,f in [('L',2),('R',12)]:
 v=pose(f)
 # Extend the short wrist cut toward the elbow, retaining the original perimeter.
 depth=np.clip((42-v[:,1])/29,0,1)
 faces=acc(3).reshape(-1,3)
 if side=='L':
    v=v[:,[2,1,0]]
    faces=faces[:,::-1]
    v+=np.array([-280,90,720-v[(v[:,1]<130)&(abs(v[:,0]-10)<45),2].min()])
 else:
    v-=np.array([-44,126.5,0])
    a=-.28
    v[:,:2]=v[:,:2]@np.array([[np.cos(a),np.sin(a)],[-np.sin(a),np.cos(a)]])
    v+=np.array([270,261,750.5])
 v[:,1]-=100*depth**1.6
 v[:,2]+=depth*2
 # Settle the wrist, tapering the adjustment to zero before the palm.
 v[:,2]-=np.clip((150-v[:,1])/42,0,1)*(6.1 if side=='L' else 2.2)
 if side=='R': v[:,0]-=10*depth
 me=b.data.meshes.new('Elena_'+side)
 me.from_pydata(v*.001,[],faces)
 me.update()
 uv=me.uv_layers.new()
 coords=acc(2).copy()
 coords[:,1]=1-coords[:,1]
 for loop in me.loops: uv.data[loop.index].uv=coords[loop.vertex_index]
 import bmesh
 bm=bmesh.new()
 bm.from_mesh(me)
 bmesh.ops.remove_doubles(bm,verts=list(bm.verts),dist=0.000001)
 # Smooth only local folds left by the source skinning at flexed joints.
 bm.verts.ensure_lookup_table()
 for iteration in range(52):
    tris=[tuple(p.index for p in face.verts) for face in bm.faces]
    local=BVHTree.FromPolygons([p.co for p in bm.verts],tris,all_triangles=True)
    ids={k for i,j in local.overlap(local) if not set(tris[i]).intersection(tris[j]) for k in tris[i]}
    if not ids: break
    region={bm.verts[k] for k in ids}
    region.update([edge.other_vert(p) for p in region for edge in p.link_edges])
    bmesh.ops.smooth_vert(bm,verts=list(region),factor=.55,use_axis_x=True,use_axis_y=True,use_axis_z=True)
 if side=='R':
    shift=[]
    for p in bm.verts:
        r=p.co-Vector((.270,.261,0))
        r.z=0
        n=r.normalized()
        w=max(0,min(1,(.076-r.length)/.04))
        shift.append((n*.011+Vector((0,0,.018)))*w*w)
 bm.to_mesh(me)
 bm.free()
 faces=[p.vertices[:] for p in me.polygons]
 for p in me.polygons:p.use_smooth=True
 o=b.data.objects.new(me.name,me)
 scene.collection.objects.link(o)
 o.select_set(True)
 b.context.view_layer.update()
 print('HAND',side,v.min(0),v.max(0))
 for x,y in [(0,0),(-7,0),(7,0),(0,-7),(0,7),(-7,-7),(7,-7),(-7,7),(7,7)]:
    if side=='L' and (x or y):continue
    o.location=(x*.001,y*.001,0)
    b.context.view_layer.update()
    tree=bvh(o)
    for n,t in solids.items():
        if (x or y) and n in ['Grip','Stem','Top']:continue
        ct=len(tree.overlap(t))
        assert not ct,(side,x,y,n,ct)
    if x==0 and y==0:
        hits=[i for i,j in tree.overlap(tree) if i<j and not set(faces[i]).intersection(faces[j])]
        assert not any(i<j and not set(faces[i]).intersection(faces[j]) for i,j in tree.overlap(tree)), "Hand mesh self intersection"
        for n,t in solids.items():
            if n.startswith(('Grip','ElbowPad','ControlPanel','JoystickBase','Stem')):
                distances=[q[3] for p in me.vertices if (q:=t.find_nearest(p.co,.005))[0] is not None]
                if distances:print('gap',side,n, min(distances)*1000)
 o.location=(0,0,0)
 if side=='L':continue
 o.shape_key_add(name='Basis')
 opened=o.shape_key_add(name='Release')
 for p,d in zip(opened.data,shift): p.co+=d
 for i in range(21):
    opened.value=min(1,i/10)
    o.location.z=max(0,i-10)*.009
    b.context.view_layer.update()
    t=bvh(o)
    assert not any(t.overlap(s) for s in solids.values()), i
    assert not any(a1<a2 and not set(faces[a1]).intersection(faces[a2]) for a1,a2 in t.overlap(t)), i
 o.location.z=0
 opened.value=0
export('ElenaDriveHands')
