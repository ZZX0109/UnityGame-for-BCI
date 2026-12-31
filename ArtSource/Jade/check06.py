"""Blender 5.2, headless static checks for Jade A06. The .blend is never saved.

blender --background --factory-startup --disable-autoexec --python-exit-code 2 -P check06.py
Pass "-- selftest" or "-- selftest-mask" to exercise the method on 05 in memory, without writing reports.
"""
from pathlib import Path
import json
import sys
import numpy as np
import bpy

sys.dont_write_bytecode=True
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE))
from verify05 import BUILD, DEST05, DEST, WORK, digest, read, xform, obj_mesh, pairs, tree
OUT=DEST/'A06'
NAMES={'head':'Jade | Head','body':'Jade | Body','jersey':'Training jersey','shorts':'Split running short','placket':'Recessed placket'}
TOL=1.e-6

def body_indices(ob):
    """Trace source body seam indices through the clothing and head masks."""
    m=ob.data
    with np.load(WORK.parent/'sculpt/AF.npz') as base:
        count=len(base['v'])
        expected=base['loops'].ravel()
    src=read(m.loops,'vertex_index',1,'i').ravel()
    if count!=len(m.vertices) or not np.array_equal(src,expected):
        raise ValueError('Body topology differs from 05. Cannot reuse neck indices.')
    tag=m.attributes.new('A06 transient body index','INT','POINT')
    tag.data.foreach_set('value',np.arange(count,dtype='i')+1)
    m.update()
    return tag.name

def evaluated_mapping(ob,tag,dag):
    m=ob.evaluated_get(dag).data
    ids=read(m.attributes[tag].data,'value',1,'i').ravel()-1
    if len(ids)==0 or np.min(ids)<0 or np.max(ids)>=len(ob.data.vertices):
        raise ValueError(f'No original indices on {ob.name} after modifiers')
    inverse=np.full(len(ob.data.vertices),-1,'i')
    inverse[ids]=np.arange(len(ids),dtype='i')
    if not np.array_equal(inverse[ids],np.arange(len(ids))):
        raise ValueError(f'{ob.name} has a one-to-many evaluated mapping')
    return inverse

def stats(mm):
    a=np.asarray(mm).astype('d')
    return dict(count=len(a),maxMm=float(a.max()),p95Mm=float(np.percentile(a,95)),medianMm=float(np.median(a))) if len(a) else dict(count=0)

def edge_summary(shape,ids):
    edges=shape['boundary']
    boundary=set(map(tuple,np.sort(edges,axis=1)))
    link=np.sort(np.column_stack((ids,np.roll(ids,-1))),axis=1)
    pts=np.isin(ids,edges)&(ids>=0)
    return dict(matchingPoints=int(pts.sum()),matchingEdges=sum(tuple(edge) in boundary for edge in link),
                uniqueBoundaryPoints=int(len(np.unique(ids[pts]))),count=len(ids),
                missingSeamIndices=np.flatnonzero(~pts).tolist())

def neck_report(shapes,body_map,model,targets,dag):
    h,b=shapes['head'],shapes['body']
    ib=body_map[model['neck']]
    ih=np.full_like(ib,-1)
    # Do not presume a head vertex order after resampling. Search open edges in world space.
    free=np.unique(h['boundary'])
    if len(free):
        for j in np.flatnonzero(ib>=0):
            pt=b['vertices'][ib[j]]
            ih[j]=free[np.argmin(np.sum((h['vertices'][free]-pt)**2,axis=1))]
    both=(ih>=0)&(ib>=0)
    h0,b0=ih[both],ib[both]
    neck=dict(headEvaluated=edge_summary(h,ih),bodyEvaluated=edge_summary(b,ib),physicallyWelded=False,
        description='Body ring traced by ordinal index through modifiers. Each remaining body point is mapped to the nearest head boundary vertex in world space. Distances use available pairs only. Objects remain separate.',
        originalCount=len(ih),availableVertexPairs=int(both.sum()))
    for key,label in [('vertices','world'),('local','local')]:
        error=np.linalg.norm(h[key][h0]-b[key][b0],axis=1)
        neck[label]=dict(**stats(1000*error),withinTolerance=int((error<TOL).sum()),toleranceMm=TOL*1000)
    neck['matchingVertexPairs']=neck['world']['withinTolerance']
    if both.all():
        reg=h['tri'][np.isin(h['tri'],ih).any(1)]
        v=h['local'][reg].astype('d')
        normals=np.cross(v[:,1]-v[:,0],v[:,2]-v[:,0])
        radius=v.mean(axis=1)-h['local'][ih].mean(axis=0)
        radius[:,2]=0
        score=np.einsum('ij,ij->i',normals,radius)/np.maximum(1e-20,np.linalg.norm(normals,axis=1)*np.linalg.norm(radius,axis=1))
        if len(score):
            neck['headBoundaryRadialNormals']=dict(triangles=len(score),inward=int((score<0).sum()),minimumCosine=float(score.min()),
                method='Triangle normals at the head seam compared with horizontal radial direction from ring centroid in local space.')
        attrs=[targets[role].evaluated_get(dag).data.attributes for role in ('head','body')]
        if all('CutWeight' in a and 'CutTangent' in a for a in attrs):
            t1,t2=[read(a['CutTangent'].data,'vector',3)[ix] for a,ix in zip(attrs,(ih,ib))]
            w=np.concatenate([read(a['CutWeight'].data,'value',1)[ix] for a,ix in zip(attrs,(ih,ib))])
            neck['customShading']=dict(maxCutTangentDifference=float(np.linalg.norm(t1-t2,axis=1).max()),
                maxCutTangentUnitError=float(np.abs(np.linalg.norm(np.vstack([t1,t2]),axis=1)-1).max()),
                cutWeightRange=[float(w.min()),float(w.max())])
    print('NECK',neck['world'],neck['headEvaluated'],neck['bodyEvaluated'],flush=True)
    return neck

def projected_eye(scene,head,key,dag):
    """Axis-aligned front silhouette of the visible corneal shell against face skin only."""
    ob=scene.objects.get('Corneal relief · '+key)
    if ob is None or ob.type!='MESH':
        return dict(available=False,reason='No matching corneal shell')
    obj=ob.evaluated_get(dag)
    m=obj.data
    p=xform(np.asarray(obj.matrix_world),read(m.vertices)).astype('f')
    f=read(m.loop_triangles,'vertices',3,'i')
    if not len(f):return dict(available=False,reason='Empty corneal shell')
    globe=tree(p,f)
    # Use one fixed world-space sampling interval, then derive the visible column limits.
    step=.00005
    def grid(coord):
        lo=int(np.ceil(float(coord.min())/step))
        hi=int(np.floor(float(coord.max())/step))
        return np.arange(lo,hi+1,dtype='d')*step
    # Anchor both eyes to the same 0.05 mm grid reflected across X=0 to avoid phase bias.
    x=grid(np.abs(p[:,0]))*(-1 if key=='R' else 1)
    z=grid(p[:,2])
    if len(x)*len(z)>900000:raise ValueError('Corneal shell extent outside expected range')
    y0=float(min(np.min(p[:,1]),head['vertices'][:,1].min())-.02)
    direction=(0.,1.,0.)
    near=head['tree'].ray_cast
    cast=globe.ray_cast
    lower=[];upper=[];cols=[];pixels=0
    for i in x:
        seen=[]
        for j in z:
            origin=(float(i),y0,float(j))
            depth=cast(origin,direction)[3]
            if depth is None:continue
            limit=near(origin,direction)[3]
            if limit is None or limit>depth:seen.append(j)
        if seen:
            lower.append(seen[0]-.5*step)
            upper.append(seen[-1]+.5*step)
            cols.append(i)
            pixels+=len(seen)
    if len(cols)<8:
        return dict(available=False,reason='Fewer than eight visible columns',visibleSamples=pixels)
    lo=np.array(lower)*1000.;hi=np.array(upper)*1000.
    centre=(lo+hi)*.5
    x0,x1=cols[0]*1000.,cols[-1]*1000.
    medialZ,lateralZ=float(np.median(centre[:3])),float(np.median(centre[-3:]))
    rep=dict(available=True,object=ob.name,visibleSamples=pixels,sampleIntervalMm=step*1000.,
             widthMm=float(abs(x1-x0)+step*1000.),heightMm=float(np.max(hi-lo)),
             outerBelowInnerMm=medialZ-lateralZ,lowerRimDescentMm=medialZ-float(lo.min()),
             medialXZMm=[x0,medialZ],lateralXZMm=[x1,lateralZ],visibleAreaMm2=pixels*(step*1000.)**2,
             shellBoundsWorldMm=[(p.min(0)*1000.).tolist(),(p.max(0)*1000.).tolist()])
    rim=scene.objects.get('Lid rims · '+key)
    if rim and rim.type=='CURVE' and len(rim.data.splines)==2:
        ev=rim.evaluated_get(dag)
        a,b=[xform(np.asarray(ev.matrix_world),read(s.points,'co',4)[:,:3])*1000 for s in ev.data.splines]
        if len(a)==len(b) and len(a)>2:
            if abs(a[0,0])>abs(a[-1,0]):a=a[::-1]
            if abs(b[0,0])>abs(b[-1,0]):b=b[::-1]
            if b[:,2].mean()>a[:,2].mean():a,b=b,a
            rep['rimCurve']=dict(pairs=len(a),maximumVerticalOpeningMm=float(np.max(a[:,2]-b[:,2])),
                 horizontalMismatchMm=float(abs(a[:,0]-b[:,0]).max()),
                 centrelineOuterBelowInnerMm=float((a[0,2]+b[0,2]-a[-1,2]-b[-1,2])*.5))
    return rep

def face_report(scene,head,dag):
    eyes={key:projected_eye(scene,head,key,dag) for key in ('R','L')}
    mirror={}
    if all(e['available'] for e in eyes.values()):
        mirror={k:abs(eyes['R'][k]-eyes['L'][k]) for k in ('heightMm','widthMm','outerBelowInnerMm')}
    print('EYES',eyes,flush=True)
    return dict(eyeGapsWorld=eyes,absoluteEyeDifferencesMm=mirror,
        method='Orthographic -Y to +Y rays in world coordinates at 0.05 mm pitch. At each x, retain the lowest and highest visible corneal samples in front of the evaluated head. Height uses the largest vertical interval. Positive outerBelowInnerMm means the median midline of the outermost three columns sits below that of the innermost three. Ignores hair, lashes and rim overlay geometry. Reported lid curve values, when available, are an independent centreline measurement. Not clinical or pixel-perfect reference metrics.')

def extra_counts(scene,dag,targets):
    extra={}
    for ob in scene.objects:
        if ob in targets.values() or ob.type not in ('MESH','CURVE','CURVES') or ob.name.startswith('Studio sweep'):continue
        shown=bool(ob.visible_get())
        rec=dict(type=ob.type,visibleInViewLayer=shown,renderFlag=not ob.hide_render,
                 materials=[m.name if m else None for m in ob.data.materials])
        if ob.type=='MESH':
            data=ob.evaluated_get(dag).data if shown else ob.data
            rec.update(points=len(data.vertices),triangles=len(data.loop_triangles),evaluated=shown)
        elif ob.type=='CURVE':
            rec.update(splines=len(ob.data.splines),controlPoints=sum(len(s.points)+len(s.bezier_points) for s in ob.data.splines))
        else:rec.update(splines=len(ob.data.curves),controlPoints=len(ob.data.points))
        extra[ob.name]=rec
    return extra

def inspect(mode):
    test=mode!='final'
    path=DEST05/'Jade-05.blend' if test else OUT/'Jade-06A.blend'
    previous=json.loads((DEST05/'checks.json').read_text(encoding='utf8'))
    model=np.load(BUILD/'head.npz')
    checksum=digest(path)
    bpy.ops.wm.open_mainfile(filepath=str(path),load_ui=False,use_scripts=False)
    scene=bpy.context.scene
    targets={}
    for role,name in NAMES.items():
        obj=scene.objects.get(name)
        if obj is None:
            possible=[o for o in scene.objects if o.type=='MESH' and name in o.name]
            if len(possible)!=1:raise ValueError(f'Cannot identify {role}: {possible}')
            obj=possible[0]
        targets[role]=obj
    if mode=='selftest-mask':
        o=targets['head']
        co=read(o.data.vertices)
        v=o.vertex_groups.new(name='Temporary rear test')
        v.add(np.flatnonzero((co[:,1]>.09)&(co[:,2]>1.56)).tolist(),1.,'REPLACE')
        md=o.modifiers.new(name='Temporary MASK',type='MASK')
        md.vertex_group=v.name
        md.invert_vertex_group=True
    for o in targets.values():
        for m in o.modifiers:
            if m.show_render!=m.show_viewport:
                raise ValueError(f'{o.name}: {m.name} differs between render and viewport. Verify on identical modifier settings.')
    tags={'body':body_indices(targets['body'])}
    try:
        bpy.context.view_layer.update()
        dag=bpy.context.evaluated_depsgraph_get()
        maps={k:evaluated_mapping(targets[k],tag,dag) for k,tag in tags.items()}
        shapes={k:obj_mesh(o,dag) for k,o in targets.items()}
        neck=neck_report(shapes,maps['body'],model,targets,dag)
        intersections=pairs(shapes)
        face=face_report(scene,shapes['head'],dag)
        extra=extra_counts(scene,dag,targets)
    finally:
        for k,tag in tags.items():
            mesh=targets[k].data
            mesh.attributes.remove(mesh.attributes[tag])
    pics=[dict(name=im.name,packed=bool(im.packed_file),source=im.source,dimensions=list(im.size),
               bytesPacked=im.packed_file.size if im.packed_file else 0) for im in bpy.data.images if im.source in ('FILE','TILED') and im.users]
    geo={k:r['metrics'] for k,r in shapes.items()}
    report=dict(blend=path.name,sha256=checksum,blender=bpy.app.version_string,previousBlendSHA256=previous['sha256'],
                activeHeadShapeKeys=[k for k in geo['head']['keys'][1:] if k['value']!=0],
                geometry=geo,coreTriangles=sum(r['triangles'] for r in geo.values()),additionalObjects=extra,
                visibleMeshTrianglesExcludingStudioAndCurves=sum(r['triangles'] for r in geo.values())+
                   sum(d['triangles'] for d in extra.values() if d['type']=='MESH' and d['visibleInViewLayer']),
                seam=neck,intersections=intersections,facial=face,images=pics,
                unpackedImages=[row['name'] for row in pics if not row['packed']],linkedLibraries=[lib.filepath for lib in bpy.data.libraries],
                scriptSHA256=digest(Path(__file__)),contactCodeSHA256=digest(HERE/'verify05.py'),
                scope='Reopened static scene. Five evaluated core meshes only for intersection checks. Excludes adjacent self-pairs, masked geometry, separate ears, hair, lashes, corneal overlays, seam curves, small details and the sewn-on placket-to-jersey interface. Single-precision Blender BVH, world metres unless specified. No motion or device testing. No assertion of image identity.')
    assert checksum==digest(path),'File changed during checks'
    payload=json.dumps(report,indent=2,ensure_ascii=False,allow_nan=False)
    if test:
        assert checksum==previous['sha256']
        assert neck['world']['maxMm']<.001 and neck['headEvaluated']['matchingEdges']==len(model['rim'])
        assert neck['bodyEvaluated']['matchingEdges']==len(model['neck'])
        for key,v in face['eyeGapsWorld'].items():
            assert v['available'] and 20<v['widthMm']<35 and 8<v['heightMm']<14
            assert abs(v['rimCurve']['maximumVerticalOpeningMm']-previous['facial']['eyeGapsWorld'][key]['heightMm'])<.001
        if mode=='selftest-mask':assert geo['head']['points']<geo['head']['sourcePoints']
        print('SELFTEST OK',mode,flush=True)
    else:
        (OUT/'checks.json').write_text(payload,encoding='utf8')
    print('ACTIVE NON-BASIS HEAD KEYS',report['activeHeadShapeKeys'],flush=True)
    print('DONE',checksum,'core',report['coreTriangles'],'images',len(pics),'unpacked',report['unpackedImages'],flush=True)
    return report

if __name__=='__main__':
    args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []
    if args not in ([],['selftest'],['selftest-mask']):raise ValueError('Unknown check06.py argument')
    inspect(args[0] if args else 'final')
