"""Blender, read-only review of the evaluated Jade 05 assembly and retained facial landmarks."""
from pathlib import Path
import sys, hashlib, json, numpy as np
import bpy
from mathutils.bvhtree import BVHTree
sys.dont_write_bytecode=True
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here))
from assembly05 import BUILD,DEST05,DEST,WORK,load04,head_world,frame,raw,flip,space

def digest(p):
    with p.open('rb') as fp:return hashlib.file_digest(fp,'sha256').hexdigest()

def crosspairs(t,f):
    hits=np.asarray(t.overlap(t),dtype='i').reshape(-1,2)
    hits=hits[hits[:,0]<hits[:,1]]
    return hits[~(f[hits[:,0],:,None]==f[hits[:,1],None,:]).any(axis=(1,2))]

def tree(p,f):
    return BVHTree.FromPolygons(p.tolist(),f.tolist(),all_triangles=True)

def head_test():
    d=np.load(BUILD/'head.npz')
    path=next(BUILD/name for name in ('finishJaw05.npz','profile05.npz','collar05.npz','neck05clean.npz','neckline05.npz','hair05precision.npz','repaired.npz','head.npz') if (BUILD/name).exists())
    p=np.load(path)['v'];f=d['f'];src=d['src']
    factor=1.67/(1.642+.124*1.036-.002433896)
    M=np.diag([factor]*3+[1.]).astype('f')
    M[2,3]=-.002433896*factor
    p=xform(M,p).astype('f')
    t=tree(p,f)
    hits=crosspairs(t,f)
    print('Head',len(p),len(f),'hits',len(hits),flush=True)
    if len(hits):
        tris=f[hits];loc=p[tris].mean(axis=(1,2))
        print('bounds m',loc.min(0),loc.max(0),'new strip cases',int((tris>=len(src)).any(axis=(1,2)).sum()),flush=True)
        bucket,count=np.unique(np.floor(loc*100).astype('i'),axis=0,return_counts=True)
        print('centimetre buckets',[(bucket[i].tolist(),int(count[i])) for i in np.argsort(count)[::-1][:30]],flush=True)
        original=xform(M,head_world(frame(load04('sculpted')[src])))
        active=(tris<len(src)).all(axis=(1,2))
        print('04 per-pair unchanged <0.01mm', int((np.linalg.norm(p[tris[active]]-original[tris[active]],axis=3).max(axis=(1,2))<1.e-5).sum()))
        print('sample triangle ids', hits[:14].tolist(),flush=True)

def read(columns,attribute='co',size=3,dtype='f'):
    arr=np.empty((len(columns),size),dtype=dtype)
    columns.foreach_get(attribute,arr.ravel())
    return arr

def xform(matrix,p):
    return p@matrix[:3,:3].T+matrix[:3,3]

def array_stats(delta):
    return {'count':len(delta),'maxMm':float(np.max(delta)*1000),'p95Mm':float(np.percentile(delta,95)*1000)}

def attributes(ob):
    return dict(matrixWorld=np.asarray(ob.matrix_world).tolist(),
                transformsLocal=np.asarray(ob.matrix_local).tolist(),
                sourcePoints=len(ob.data.vertices), sourcePolygons=len(ob.data.polygons),
                keys=[dict(name=k.name,value=k.value) for k in ob.data.shape_keys.key_blocks] if ob.data.shape_keys else [],
                modifiers=[dict(name=m.name,type=m.type,viewport=m.show_viewport,render=m.show_render) for m in ob.modifiers])

def oriented_edges(tri,vertex_count):
    # 64-bit sorted vertex tuples identify repeated indexed triangles.
    assert int(vertex_count)**3<2**63
    t=tri.astype(np.int64)
    n=vertex_count
    a=t.ravel();b=t[:,[1,2,0]].ravel()
    edge=np.minimum(a,b)*n+np.maximum(a,b)
    unique,rev,counts=np.unique(edge,return_inverse=True,return_counts=True)
    signed=np.bincount(rev.ravel(),weights=np.where(a<b,1.,-1.),minlength=len(unique))
    conflicts=np.count_nonzero((counts==2)&(signed!=0))
    key=np.sort(t,axis=1)
    distinct=np.unique(key[:,0]*n*n+key[:,1]*n+key[:,2])
    return dict(duplicateIndexedTriangles=len(t)-len(distinct),sharedTriangleEdgeWindingConflicts=int(conflicts))

def obj_mesh(o,dag):
    eo=o.evaluated_get(dag)
    m=eo.data
    local=read(m.vertices)
    world=xform(np.array(eo.matrix_world),local).astype('f')
    assert np.isfinite(world).all()
    tri=read(m.loop_triangles,'vertices',3,'i')
    assert tri.min()>=0 and tri.max()<len(local)
    out=attributes(o)
    out.update(oriented_edges(tri,len(local)))
    detail=read(m.loops,'edge_index',1,'i').ravel()
    n=np.bincount(detail,minlength=len(m.edges))
    bad=int((n>2).sum())
    boundary=read(m.edges,'vertices',2,'i')[n==1]
    tt=tree(world,tri)
    contacts=crosspairs(tt,tri)
    v1,v2,v3=world[tri].transpose(1,0,2)
    sides=np.linalg.norm(np.cross(v2-v1,v3-v1),axis=1)
    if o.name.startswith('Jade | '):
        out['nonAdjacentTriangleContactsLocal']=len(crosspairs(tree(local,tri),tri))
    out.update(name=o.name,localMin=local.min(0).tolist(),localMax=local.max(0).tolist(),
               worldMin=world.min(0).tolist(),worldMax=world.max(0).tolist(),
               triangles=len(tri),points=len(world),looseEdges=int((n==0).sum()),boundaryEdges=len(boundary),
               moreThanTwoFacesPerEdge=bad,zeroArea=int((sides<=0).sum()),nonAdjacentTriangleContacts=len(contacts),
               uv=[uv.name for uv in m.uv_layers],materials=[a.name if a else None for a in m.materials])
    if len(contacts):
        u=world[tri[contacts[:,0]]].mean(1)
        out['contactCentroidsBoundsWorld']=[u.min(0).tolist(),u.max(0).tolist()]
        out['contactSampleWorld']=u[:8].tolist()
    print('EVALUATED',o.name,len(tri),'edges',bad,'open',len(boundary),'zero',out['zeroArea'],'self',len(contacts),flush=True)
    return dict(local=local,vertices=world,tri=tri,tree=tt,boundary=boundary,metrics=out)

def edges_at_rim(p,edges,rim):
    # Several vertices may lie on the same UV seam, so match in three dimensions.
    ids=np.unique(edges)
    if not len(ids):return {'matchingPoints':0,'matchingEdges':0}
    distances=np.linalg.norm(p[ids,None,:]-rim[None,:,:],axis=2)
    closest=ids[np.argmin(distances,axis=0)]
    d=np.linalg.norm(p[closest]-rim,axis=1)
    actual=set(map(tuple,np.sort(edges,axis=1)))
    links=np.sort(np.stack([closest,np.roll(closest,-1)],axis=1),axis=1)
    return dict(matchingPoints=int((d<1.e-6).sum()),matchingEdges=sum(tuple(e) in actual for e in links),
                uniqueBoundaryPoints=int(len(np.unique(closest))),**array_stats(d))

def inspect_seam(head,body,model,scenehead,scenebody):
    head_ids=model['rim'];body_ids=model['neck']
    rawhead=head['local'][head_ids];wh=head['vertices'][head_ids]
    rawbody=read(scenebody.data.vertices)[body_ids]
    if scenebody.data.shape_keys:
        keys=scenebody.data.shape_keys.key_blocks
        rawbody=read(keys[0].data)[body_ids].astype('d')
        for key in list(keys)[1:]:
            if key.value and not key.mute:
                assert not key.vertex_group
                rawbody+=key.value*(read(key.data)[body_ids]-read(key.relative_key.data)[body_ids])
    wb=xform(np.asarray(scenebody.matrix_world),rawbody)
    out=dict(local=array_stats(np.linalg.norm(rawhead-rawbody,axis=1)),
             world=array_stats(np.linalg.norm(wh-wb,axis=1)),
             headEvaluated=edges_at_rim(head['vertices'],head['boundary'],wh),
             bodyEvaluated=edges_at_rim(body['vertices'],body['boundary'],wh),
             physicallyWelded=False,
             description='Separate meshes. Upper head boundary vertices versus indexed pre-mask body shape-key positions, then each evaluated boundary checked against the same loop. Tolerance 0.001 mm.')
    out['headFromOriginalRingLocal']=array_stats(np.linalg.norm(rawhead-model['v'][head_ids],axis=1))
    base_body=np.load(WORK.parent/'sculpt/AF.npz')['v'][body_ids]
    out['bodyFromOriginalRingLocal']=array_stats(np.linalg.norm(rawbody-base_body,axis=1))
    triangles=head['tri'][np.isin(head['tri'],head_ids).any(1)]
    region=head['local'][triangles].astype('d')
    n=np.cross(region[:,1]-region[:,0],region[:,2]-region[:,0])
    radial=region.mean(1)-[0.,.05,1.505]
    radial[:,2]=0.
    cosine=(n*radial).sum(1)/np.maximum(np.linalg.norm(n,axis=1)*np.linalg.norm(radial,axis=1),1.e-20)
    out['headBoundaryRadialNormals']=dict(triangles=len(triangles),inward=int((cosine<0).sum()),minimumCosine=float(cosine.min()),
                                          method='Dot product against horizontal radial vector from (0,50,1505) mm in local head space.')
    def custom(o,idx):
        a=o.data.attributes
        if 'CutTangent' not in a or 'CutWeight' not in a:return None
        t=read(a['CutTangent'].data,'vector',3,'f')[idx]
        w=read(a['CutWeight'].data,'value',1,'f').ravel()[idx]
        return t,w
    h=custom(scenehead,head_ids)
    b=custom(scenebody,body_ids)
    if h is not None and b is not None:
        weights=np.r_[h[1],b[1]]
        out['customShading']=dict(maxCutTangentDifference=float(np.linalg.norm(h[0]-b[0],axis=1).max()),
            maxCutTangentUnitError=float(np.abs(np.linalg.norm(np.vstack([h[0],b[0]]),axis=1)-1.).max()),
            cutWeightRange=[float(weights.min()),float(weights.max())])
    print('NECK',out,flush=True)
    return out

def pairs(objects):
    tests=[('head','body'),('head','jersey'),('head','shorts'),('head','placket'),
           ('body','jersey'),('body','shorts'),('body','placket'),('jersey','shorts'),('shorts','placket')]
    result={}
    for a,b in tests:
        va,vb=objects[a],objects[b]
        pairs=np.asarray(va['tree'].overlap(vb['tree']),dtype='i').reshape(-1,2)
        note=dict(raw=len(pairs))
        if a=='head' and b=='body':
            # Contacts along two separate but position-matched boundaries are expected.
            if len(pairs):
                left=va['vertices'][va['tri'][pairs[:,0]]]
                right=vb['vertices'][vb['tri'][pairs[:,1]]]
                matched=np.linalg.norm(left[:,:,None]-right[:,None,:],axis=3).min(axis=(1,2))<1.e-6
                pairs=pairs[~matched]
            note['withoutMatchedSeamVertices']=len(pairs)
        if len(pairs):
            p=va['vertices'][va['tri'][pairs[:,0]]].mean(axis=1)
            note['contactCentroidsBoundsWorld']=[p.min(0).tolist(),p.max(0).tolist()]
        print('PAIR',a,b,note,flush=True)
        result[a+' / '+b]=note
    return result

def facial(scene,head,m,old):
    src=m['src']
    ids=raw('landmarks')
    landmarks=np.searchsorted(src,ids)
    assert np.array_equal(ids,src[landmarks])
    original=load04('sculpted')
    calibrated=head_world(frame(original[ids]))
    current=head['local'][landmarks]
    delta=np.linalg.norm(current-calibrated,axis=1)
    pt=head['vertices'][landmarks]
    marks=[dict(key=prev['label'],v04=int(i),v05=int(j),localOffsetMm=float(d*1000),worldMm=(co*1000).tolist()) for i,j,prev,d,co in zip(ids,landmarks,old['landmarks'],delta,pt)]
    x,y,z=m['q'].T
    ocular=(abs(abs(x)-30.66)<19.5)&(y>-15)&(y<13)&(z>-25)
    ref=head_world(frame(original[src[ocular]]))
    distances=np.linalg.norm(ref-head['local'][:len(src)][ocular],axis=1)
    rims={}
    for label,i,j in [('R',1,0),('L',2,3)]:
        o=scene.objects['Lid rims · '+label]
        top,bot=[xform(np.asarray(o.matrix_world),read(s.points,'co',4)[:,:3]) for s in o.data.splines]
        gap=(top[:,2]-bot[:,2])*1000.
        rims[label]=dict(pairs=len(gap),heightMm=float(gap.max()),widthMm=float(abs(pt[i,0]-pt[j,0])*1000),
                         outerBelowInnerMm=float((pt[i,2]-pt[j,2])*1000.),sourceHeightMm=old['eyelids'][label]['maxHeightMm'])
    print('FACE',rims,'max mm',float(delta.max()*1000),array_stats(distances),flush=True)
    return dict(landmarks=marks,eyeGapsWorld=rims,eyePatchLocalDeltaAgainstTransformed04=array_stats(distances),
                landmarkLocalDeltaAgainstTransformed04=array_stats(delta),
                method='The 04 head is reoriented and uniformly resized. Deltas compare local positions to the transformed 04 points. World sizes include final parent scale.')

def patch_review(model,head,rawbody):
    def displacement(p,q):
        move=np.linalg.norm(p-q,axis=1)*1000.
        changed=move[move>0]
        return dict(movedPoints=len(changed),deltaMm_50_95_99_max=np.percentile(changed,[50,95,99,100]).tolist() if len(changed) else [0.]*4)
    hx=hashlib.sha256(head).hexdigest()
    base=json.loads((BUILD/'repair.json').read_text(encoding='utf8'))
    expected=np.load(BUILD/'repaired.npz')['v']
    assert hashlib.sha256(expected).hexdigest()==base['shapeSha256']
    chosen='repaired.npz'
    repaired=base.copy()
    stages=[('hair05precision.npz','precisionAdjustment','Numerically sensitive contacts on two rear triangles under the final world transform.'),
            ('neckline05.npz','neckFairing','Shape the collar transition while retaining the indexed neck ring.'),
            ('neck05clean.npz','neckCleanup','A 3 mm Gaussian displacement field followed by local relaxation of intersecting folds.'),
            ('collar05.npz','pairedCollar','Coordinated collar relaxation across both editable meshes, including the entire indexed boundary.'),
            ('jaw05.npz','submandibularFairing','Smooth the scanned creases underneath the jaw, with local overlap correction.'),
            ('profile05.npz','lateralProfile','Fit a continuous lateral neck profile above the seam.'),
            ('finishJaw05.npz','finalProfile','Local surface cleanup in the rear neck profile.')]
    sources=[(filename,key,reason,np.load(BUILD/filename)['v']) for filename,key,reason in stages if (BUILD/filename).exists()]
    stage=max((i for i,s in enumerate(sources) if np.array_equal(head,s[3])),default=-1)
    if stage>=0:repaired['firstPass']=base
    for filename,key,reason,points in sources[:stage+1]:
        changed=(points!=expected).any(1)
        repaired[key]=dict(**displacement(points,expected),
            shapeSha256=hashlib.sha256(points).hexdigest(),reason=reason,
            unchangedFromPreviousSeamPoints=int((~changed[model['rim']]).sum()),
            localBoundsMm=[(points[changed].min(0)*1000.).tolist(),(points[changed].max(0)*1000.).tolist()] if changed.any() else [])
        if changed.sum()<16:repaired[key]['pointIDs']=np.flatnonzero(changed).tolist()
        expected=points
        chosen=filename
    repaired.update(**displacement(head,model['v']),shapeSha256=hashlib.sha256(expected).hexdigest())
    repaired['sourcePatch']=chosen
    repaired['matchesSceneMesh']=np.array_equal(head,expected)
    repaired['sceneShapeSha256']=hx
    x,y,z=model['q'].T
    eyes=np.flatnonzero((abs(abs(x)-30.66)<19.5)&(y>-15)&(y<13)&(z>-25))
    landmarks=np.searchsorted(model['src'],raw('landmarks'))
    locked=np.unique(np.r_[eyes,landmarks])
    repaired['lockedNeckDuringFirstPass']=repaired.pop('lockedNeck')
    repaired['neckRingFromOriginal']=displacement(head[model['rim']],model['v'][model['rim']])
    repaired['protectedRegions']='Eye patch and 13 facial points. Both sides of neck ring adjusted together in paired collar step.'
    repaired['protectedMovementMm']=float((np.linalg.norm(head[locked]-model['v'][locked],axis=1)*1000).max())
    baseline=np.load(WORK.parent/'sculpt/AF.npz')['v']
    fingers=abs(baseline[:,0])>.46
    toes=baseline[:,2]<.07
    neck=baseline[:,2]>1.49
    patches=[BUILD/'bodycollar05.npz',BUILD/'body05repair.npz']
    chosen=next((p for p in patches if p.exists() and np.array_equal(rawbody,np.load(p)['v'])),None)
    base_patch=np.load(patches[1])['v'] if patches[1].exists() else baseline
    body=dict(**displacement(rawbody,baseline),sceneShapeSha256=hashlib.sha256(rawbody).hexdigest(),
              sourcePatch=chosen.name if chosen else None,matchesSceneMesh=bool(chosen),
              fingers=displacement(rawbody[fingers],baseline[fingers]),
              toes=displacement(rawbody[toes],baseline[toes]),
              outsideHandFootAndNeck=displacement(rawbody[~(fingers|toes|neck)],baseline[~(fingers|toes|neck)]),
              collarFromExtremityRepair=displacement(rawbody,base_patch),
              neckRingFromOriginal=displacement(rawbody[model['neck']],baseline[model['neck']]),
              method='Local quad relaxation of hand and foot folds followed by coordinated neck fairing. AF source file and topology preserved. Distances in local AF millimetres.')
    return repaired,body

def inspect():
    path=DEST05/'Jade-05.blend'
    old=json.loads((DEST/'Eyes04'/'checks.json').read_text(encoding='utf8'))
    model=np.load(BUILD/'head.npz')
    bpy.ops.wm.open_mainfile(filepath=str(path),load_ui=False,use_scripts=False)
    scene=bpy.context.scene
    bpy.context.view_layer.update()
    dag=bpy.context.evaluated_depsgraph_get()
    named={'head':'Jade | Head','body':'Jade | Body','jersey':'Training jersey','shorts':'Split running short','placket':'Recessed placket'}
    targets={k:next(o for o in scene.objects if name in o.name) for k,name in named.items()}
    shapes={k:obj_mesh(obj,dag) for k,obj in targets.items()}
    head=shapes['head'];body=shapes['body']
    neck=inspect_seam(head,body,model,targets['head'],targets['body'])
    intersections=pairs(shapes)
    face=facial(scene,head,model,old)
    pics=[dict(name=im.name,packed=bool(im.packed_file),source=im.source,bytesPacked=im.packed_file.size if im.packed_file else 0,
               dimensions=list(im.size)) for im in bpy.data.images if im.source in ('FILE','TILED') and im.users]
    summary={}
    for o in scene.objects:
        if o.type=='MESH':
            if o in targets.values():continue
            if not o.name.startswith(('Corneal relief','Jade | Hair Cards')):continue
            summary[o.name]=dict(points=len(o.data.vertices),triangles=len(o.data.loop_triangles),hiddenRender=bool(o.hide_render or all(c.hide_render for c in o.users_collection)))
    repaired,body_repair=patch_review(model,head['local'],read(targets['body'].data.vertices))
    repaired['after']=head['metrics']['nonAdjacentTriangleContactsLocal']
    print('IMAGES',len(pics),'unpacked',[entry['name'] for entry in pics if not entry['packed']],'repair match',repaired['matchesSceneMesh'],flush=True)
    record=dict(blend=path.name,sha256=digest(path),blender=bpy.app.version_string,
           geometry={key:record['metrics'] for key,record in shapes.items()},additionalMeshCounts=summary,
           highTrianglesWithoutCurvesOrHiddenCards=sum(m['metrics']['triangles'] for m in shapes.values())+sum(d['triangles'] for d in summary.values() if not d['hiddenRender']),
           seam=neck,intersections=intersections,facial=face,scanRepair=repaired,bodyRepair=body_repair,images=pics,
           unpackedImages=[row['name'] for row in pics if not row['packed']], linkedLibraries=[lib.filepath for lib in bpy.data.libraries],
           scope='Reopened static pose only. Evaluated Blender meshes including masks and garment thickness. Contacts from single-precision Blender BVH in world metres unless noted. Excludes self-pairs sharing vertices, hair, corneal overlays, curve detail and the sewn-on zipper-to-jersey interface. No motion or device results.')
    (DEST05/'checks.json').write_text(json.dumps(record,ensure_ascii=False,indent=2,allow_nan=False),encoding='utf8')
    print('FINISHED',record['highTrianglesWithoutCurvesOrHiddenCards'],flush=True)
if __name__=='__main__':
    if 'head' in sys.argv:head_test()
    else:inspect()
