"""Independent local shoulder clearance and side-elevation check.
Blender -b --factory-startup --disable-autoexec -P tail06check.py -- side front rear
"""
from pathlib import Path
import bpy,sys,numpy as np,time,json,hashlib
from mathutils import Vector
from mathutils.bvhtree import BVHTree
here=Path(__file__).resolve().parent
sys.dont_write_bytecode=True
sys.path[:0]=[str(here),str(here.parent/'H02S')]
import tail06, studio
root=here.parents[2]/'LL01-Sculpt-Preview'
work=root/'work/jade/pony06/tail'
work.mkdir(exist_ok=True,parents=True)
args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []
reopen='saved' in args
if reopen:
    args.remove('saved')
    path=root/'Jade/A06/Jade-06A.blend'
    bpy.ops.wm.open_mainfile(filepath=str(path),load_ui=False,use_scripts=False)
    sc=bpy.context.scene
    shirt=sc.objects['AF · Training jersey']
    obs=[o for o in sc.objects if o.name.startswith(('A · Tail ','A · Elastic '))]
    assert len(obs)==6
    assert all(np.allclose(o.matrix_world,shirt.matrix_world) for o in obs)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc=bpy.context.scene
    with bpy.data.libraries.load(str(root/'Jade/Studio05/Jade-05.blend'),link=False) as (a,b):
        b.objects=['AF · Training jersey']
    shirt=b.objects[0]
    shirt.parent=None
    sc.collection.objects.link(shirt)
    holder=bpy.data.objects.new('identity',None);sc.collection.objects.link(holder)
    start=time.time();obs=tail06.make(sc.collection,holder)
    print('built',len(obs),'objects in',time.time()-start,flush=True)
def read(me,k,n,d='f'):
    a=np.empty((len(me),n),d);me.foreach_get(k,a.ravel());return a
bpy.context.view_layer.update();dg=bpy.context.evaluated_depsgraph_get()
def tri(o):
    m=o.evaluated_get(dg).to_mesh();m.calc_loop_triangles()
    x=read(m.vertices,'co',3)*1e3
    t=read(m.loop_triangles,'vertices',3,'i')
    o.evaluated_get(dg).to_mesh_clear()
    return x,t
x,f=tri(shirt)
tr=BVHTree.FromPolygons(x.tolist(),f.tolist(),all_triangles=True)
record=dict(file=tail06.__file__,sha=hashlib.sha256(Path(tail06.__file__).read_bytes()).hexdigest(),version=bpy.app.version_string,
  scope='Local millimetres, Blender evaluated triangles, tested against the fitted Jade 05 jersey in a neutral A-pose. Hair/hair and hair/elastic contacts intentionally not counted. This isolates the fall, excluding the head and other hair.',parts={})
parts=record['parts'];wrap=[]
if reopen:
    h=sc.objects['Jade | Head']
    assert np.allclose(h.matrix_world,shirt.matrix_world)
    hv,hf=tri(h)
    hf=hf[(hv[hf,1]>45.).any(1)]
    rear=BVHTree.FromPolygons(hv.tolist(),hf.tolist(),all_triangles=True)
    record['scope']='Reopened 06A, local mm. Evaluated fall and hair elastics tested against the posterior head and fitted 06A jersey at rest. Vertex distances below local Z=1515. Excludes swept scalp hair, wisps, hair-to-hair and hair/elastic contacts. No motion tests.'
    record['headScope']='Evaluated posterior triangles with any y > 45 mm. Tested tail triangles with any y < 120 mm.'
    record['blendSHA256']=hashlib.sha256(path.read_bytes()).hexdigest()
    record['millimetresPerLocalMm']=float(shirt.parent.scale.x)
elif 'head' in args:
    args.remove('head')
    grid=work.parent/'surface.npy'
    data=np.load(grid)
    i=np.arange(data.shape[0]*data.shape[1]).reshape(data.shape[:2])
    j=np.roll(i,-1,1)
    q=np.stack([i[:-1],j[:-1],j[1:],i[1:]],axis=-1).reshape(-1,4)
    v=data.reshape(-1,3)
    q=q[(v[q,1]>50.).any(1)]
    rear=BVHTree.FromPolygons(v.tolist(),q.tolist(),all_triangles=False)
    record['headScope']='Posterior quad grid at y>50 mm, excluding swept hair and neck bridge'
    record['surfaceSHA256']=hashlib.sha256(grid.read_bytes()).hexdigest()
else:rear=None
cloud=[]
for ob in obs:
    x,t=tri(ob)
    zone=np.flatnonzero(x[:,2]<1515.)
    if zone.size:
        pairs=tr.overlap(BVHTree.FromPolygons(x.tolist(),t.tolist(),all_triangles=True))
        closest=min(tr.find_nearest(x[i])[3] for i in zone)
    else:pairs=[];closest=None
    cloud.append(x)
    area=np.linalg.norm(np.cross(x[t[:,1]]-x[t[:,0]],x[t[:,2]]-x[t[:,0]]),axis=1)*.5
    parts[ob.name]=dict(triangles=len(t),contacts=len(pairs),minArea=float(area.min()),zero=int(np.count_nonzero(area==0.)),nearestVertexBelow1515mm=closest)
    if rear is not None:
        idx=np.flatnonzero(x[:,1]<120.)
        near=min((rear.find_nearest(x[k])[3] for k in idx[::11]),default=None)
        filt=t[(x[t,1]<120.).any(1)]
        tested=BVHTree.FromPolygons(x.tolist(),filt.tolist(),all_triangles=True)
        parts[ob.name].update(headCrossings=len(rear.overlap(tested)),sampledHeadMin=near)
    if ob.type=='MESH':
        acc=BVHTree.FromPolygons(x.tolist(),t.tolist(),all_triangles=True)
        pairs=np.asarray(acc.overlap(acc),dtype='i').reshape(-1,2)
        pairs=pairs[pairs[:,1]>pairs[:,0]]
        pairs=pairs[~(t[pairs[:,0],:,None]==t[pairs[:,1],None,:]).any(axis=(1,2))]
        vol=np.einsum('ij,ij',np.cross(x[t[:,0]].astype('d'),x[t[:,1]]),x[t[:,2]])/6.
        ed=np.sort(np.stack([t.ravel(),np.roll(t,-1,1).ravel()],axis=1),axis=1)
        _,cnt=np.unique(ed,axis=0,return_counts=True)
        parts[ob.name].update(selfIntersections=len(pairs),volume=vol,nonManifold=int((cnt!=2).sum()))
        if 'Elastic' in ob.name:wrap.append(acc)
        if len(pairs):print('bad',ob.name,'extent',x[t[pairs]].min((0,1,2)),x[t[pairs]].max((0,1,2)),flush=True)
    print(ob.name,parts[ob.name],flush=True)
record['tieContacts']=len(wrap[0].overlap(wrap[1]));print('elastic pair',record['tieContacts'])
cloud=np.concatenate(cloud)
print('all bounds',cloud.min(0),cloud.max(0))
for zz in range(1520,1711,10):
    x,y,z=cloud.T
    hit=y[(abs(z-zz)<5.)&(abs(x)<23.)]
    if len(hit):
        print('profile',zz, np.percentile(hit,[0,3,98,100]).round(1))
record['bounds']=[cloud.min(0).tolist(),cloud.max(0).tolist()]
(work/'checks.json').write_text(json.dumps(record,indent=2,ensure_ascii=False),encoding='utf8')
if reopen:
    (path.parent/'tail-check.json').write_text(json.dumps(record,indent=2,ensure_ascii=False),encoding='utf8')
    print('CHECKED',len(obs),'reopened parts')
    sys.exit(0)
studio.studio()
sc.render.resolution_x=640;sc.render.resolution_y=1024
sc.cycles.device='CPU';sc.cycles.samples=10;sc.view_settings.exposure=-.63
sc.cycles.max_bounces=3
sc.render.use_simplify=True
sc.cycles.texture_limit_render='1024'
sc.render.use_persistent_data=True
for view in args:
    phi=np.deg2rad(dict(side=90,front=0,rear=180,bend=123)[view])
    at=Vector((0.,.104,1.584));cam=sc.camera
    cam.location=at+Vector((np.sin(phi)*2.4,-np.cos(phi)*2.4,0))
    studio.look(cam,at);cam.data.type='ORTHO';cam.data.ortho_scale=.4063492063
    sc.objects['Studio sweep'].rotation_euler.z=phi
    sc.render.filepath=str(work/(view+'.png'))
    bpy.ops.render.render(write_still=True)
