"""Read-only static verification of the two ear elements with Blender 5.2.3 LTS.
Supply -- [path-to-blend] to check an assembled model. Otherwise regenerates the two
auricles and uses the corresponding raw local surface mesh as a benchmark.
"""
import bpy, sys, json, numpy as np, hashlib
from pathlib import Path
from mathutils.bvhtree import BVHTree
HERE=Path(__file__).resolve().parent
D=HERE.parents[2]/'LL01-Sculpt-Preview/work/jade/pony06/ear'
sys.dont_write_bytecode=True
sys.path.insert(0,str(HERE))
import ear06
args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []
def digest(file):
    with file.open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def get(data,name,k,kind='f'):
    a=np.empty((len(data),k),kind)
    data.foreach_get(name,a.ravel())
    return a
def triangulated(o):
    m=o.data
    m.calc_loop_triangles()
    v=get(m.vertices,'co',3);f=get(m.loop_triangles,'vertices',3,'i')
    return v,f
def bvh(v,f):
    return BVHTree.FromPolygons(v.tolist(),f.tolist(),all_triangles=True)
def world(obj,v):
    M=np.asarray(obj.matrix_world)
    return (v@M[:3,:3].T+M[:3,3]).astype('f')
def self_count(v,f):
    t=bvh(v,f);hits=np.asarray(t.overlap(t),dtype='i').reshape(-1,2)
    hits=hits[hits[:,0]<hits[:,1]]
    return int(np.count_nonzero(~(f[hits[:,0],:,None]==f[hits[:,1],None,:]).any(axis=(1,2))))
def subset(v,f):
    mask=(v[:,2]>1.57)&(v[:,2]<1.68)&(v[:,1]>-.035)&(v[:,1]<.082)
    k,t=np.unique(f[mask[f].all(1)].ravel(),return_inverse=True)
    return bvh(v[k],t.reshape(-1,3))
def raw_head():
    a=np.load(D.parent/'surface.npy')
    a=a[(a[:,400,2]>1572.)&(a[:,400,2]<1678.)]
    rows,cols,_=a.shape
    i=np.arange((rows-1)*cols,dtype='i').reshape(-1,cols)
    j=np.roll(i,-1,1)
    f=np.stack([i,j,j+cols,i+cols],2).reshape(-1,4)
    t=np.vstack([f[:,[0,1,2]],f[:,[2,3,0]]])
    return bvh((a.reshape(-1,3)*.001).astype('f'),t)
def projected(x,sign):
    return np.column_stack([1038.+2.52*x[:,1],370.-2.52*(x[:,2]-1642.)])
def inspect(ob,sign,head):
    v,f=triangulated(ob)
    tri=v[f]
    area=np.linalg.norm(np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0]),axis=1)*.5e6
    ed=np.stack([f,np.roll(f,-1,axis=1)],axis=-1).reshape(-1,2)
    pairs,count=np.unique(np.sort(ed,1),axis=0,return_counts=True)
    border=pairs[count==1]
    assert np.all(np.unique(border,return_counts=True)[1]==2)
    uv=get(ob.data.uv_layers.active.data,'uv',2)
    assert np.isfinite(uv).all()
    def measure(p):
        hit=head.ray_cast((.18*sign,float(p[1]),float(p[2])),(-sign,0.,0.),.18)
        if hit[0] is None:raise AssertionError(p)
        return sign*(hit[0][0]-p[0])*1000.
    depths=np.array([measure(pt) for pt in v])
    samples=np.concatenate([(1-k)*v[border[:,0]]+k*v[border[:,1]] for k in [0.,.25,.5,.75,1.]])
    d=np.array([measure(pt) for pt in samples])
    exposed=v[depths<0]*1000.
    center=projected(exposed,sign)
    result=dict(objectName=ob.name,points=len(v),quads=len(ob.data.polygons),triangles=len(f),
        minAreaMm2=float(area.min()),degenerate=int((area<1.e-9).sum()),
        multiEdges=int((count>2).sum()),rimEdges=len(border),rimSamples=len(samples),
        minRimInsetLocalMm=float(d.min()),maxRimInsetLocalMm=float(d.max()),
        exposedRimSamples=int((d<=0).sum()),exposedVertexRangeLocalMm=[exposed.min(0).tolist(),exposed.max(0).tolist()],
        exposedProfileBoundsPxA=[center.min(0).tolist(),center.max(0).tolist()],
        localSelfCrossingPairs=self_count(v,f),worldSelfCrossingPairs=self_count(world(ob,v),f),uvOutside=int(((uv<0)|(uv>1)).any(1).sum()))
    print(ob.name,result,flush=True)
    return v,result
if args:
    path=Path(args[0]).resolve()
    bpy.ops.wm.open_mainfile(filepath=str(path),load_ui=False,use_scripts=False)
    scene=bpy.context.scene
    headob=scene.objects['Jade | Head']
    tree=subset(*triangulated(headob))
    objects=[scene.objects['Jade | Auricle · '+k] for k in ['L','R']]
    assert all(np.allclose(np.asarray(headob.matrix_world),np.asarray(o.matrix_world)) for o in objects)
    meta=dict(file=path.name,sha256=digest(path),head='Reopened actual local head, sampled lateral rays.')
    name='reopen-ear.json'
else:
    bpy.ops.wm.read_factory_settings(use_empty=True);scene=bpy.context.scene
    objects=ear06.make(scene.collection,None);tree=raw_head()
    meta=dict(head='Work surface.npy in local coordinates before parent transform.',surfaceSHA256=digest(D.parent/'surface.npy'))
    name='raw-ear.json'
left,la=inspect(objects[0],1,tree)
right,ra=inspect(objects[1],-1,tree)
error=float(np.linalg.norm(left*[-1,1,1]-right,axis=1).max()*1000.)
out=dict(**meta,blender=bpy.app.version_string,scriptSHA256=digest(Path(ear06.__file__)),derivedFrom='Sean Buckley, Olaf Delgado-Friedrichs et al., CharMorph Vitruvian c252d1fc, CC0, AF fitted paired ears.',
         scope='Separate static ear meshes. Intended overlap at attachment zone. Lateral head rays at 5 points per open edge, including shared endpoints. Self-contact excludes face pairs with a common index. Overlap with hair and movement not tested. UV set is for lateral preview and does not represent a final bake.',
         symmetryMaxDeltaMm=error,ears=[la,ra])
(D/name).write_text(json.dumps(out,indent=2,ensure_ascii=False),encoding='utf8')
assert error<.001
for item in out['ears']:
    for key in ['degenerate','multiEdges','exposedRimSamples','localSelfCrossingPairs','worldSelfCrossingPairs','uvOutside']:
        assert item[key]==0,(key,item[key])
print('EAR CHECK OK',name)
