"""Rebuild B39 runtime meshes, four closed chains and the per-instance ledger.
Run against the verified, metre-space OBJ. All computation until serialization is in mm.
"""
from cad import *
import csv,json,sys,struct
import fast_simplification as simplify
root=Path(__file__).resolve().parents[2]
src=Path(sys.argv[1])
out=Path(sys.argv[2]);out.mkdir(exist_ok=True,parents=True)
assets=root/'Assets/VirtualHand/Experiments/R6/Resources'
docs=root/'Docs/Integration/ExoOKR'
ps=parts(src/'hand_assembly_m.obj')
table=list(csv.DictReader((src/'parts.csv').open(encoding='utf-8-sig')))
assert len(ps)==39 and sum(len(f) for v,f in ps.values())==156186
assert all(f.min()>=0 and f.max()<len(v) for v,f in ps.values())
pins=[]; fits=[]; shapes={}; mappings={}
# Point labels P Q B C D E F G H I. Body endpoints determine each rigid transform.
edges=[(8,9),(0,2),(4,6),(1,3),(2,3),(5,6),(7,9)]
roles=['distal socket','input lever','ternary coupler','base rocker','floating rocker','proximal socket','tie']
jointOwners=[(1,),(3,),(1,4),(3,4),(3,2),(4,5),(2,5),(2,6),(0,5),(0,6)]
for finger,g in enumerate(groups):
    B,x,points,rings=pinset(ps,g)
    angle=math.degrees(math.atan2(B[0,2],B[0,0]))
    # Use a common line for both sides, recording the original manufacturing offsets independently.
    joint=[]
    for j,ids in enumerate(jointOwners):
        a=points[j]
        for part in ids:
            candidates=rings[part]
            best=min(candidates,key=lambda v:abs(complex(*v[:2])-a))
            err=abs(complex(*best[:2])-a)
            assert err<.15,(g[part],j,err)
            fits.append([finger,g[part],'PQBCDEFGHI'[j],*best,err,'paired planes' if best[4]-best[3]>.1 else 'single face'])
        joint.append([a.real,-a.imag])
    pins.append(dict(ids=g,yaw=angle,lateral=x,points=joint))
    for k,id in enumerate(g):
        v,f=ps[id];w=v@B;w[:,0]-=x;w[:,2]*=-1
        if k in (0,5):
            # Keep the CAD pin bosses and bridge. Replace the undersized closed walls below
            # the hinge with an open, padded saddle on the visual finger.
            # Re-space the two cheek plates along their common pin, keeping
            # every bore on its YZ circle. Only the centre bridge is shortened.
            width=np.max(abs(w[np.unique(f),0]))
            dx=max(0.,width-[9.2,9.0,8.5,8.0][finger])
            w[:,0]-=dx*np.clip(w[:,0]/(dx+3.),-1,1)
            lower=points[8].real-2.0
            f=f[w[f,1].min(axis=1)>=lower]
        # Separate cheek faces and shim the nested lever layers along the pin.
        # No changes to Y/Z, hole diameters, centres, zero angles or bar lengths.
        if k==0:w[:,0]-=1.8*np.clip(w[:,0]/5,-1,1)
        else:w[:,0]+=[0,0,.06,0,-.06,0,.12][k]
        shapes[id]=(w,f)
        first,last=edges[k]
        mappings[id]=(roles[k],joint[first],f'chain {finger+1} / ' + 'PQBCDEFGHI'[first],f'closure {first}-{last}',angle)
    for degree in range(-78,11):
        cur=solve(points,degree)
        assert all(abs(abs(cur[a]-cur[b])-abs(points[a]-points[b]))<.03 for a,b in edges)
v,f=ps[3]
f=f[v[f,1].min(axis=1)>-.01]
# Remove the unused tall mounting ear above the little-finger slot.
c=v[f].mean(axis=1)
f=f[~((c[:,0]>29)&(c[:,1]>3.5)&(c[:,2]<-10))]
# Remove orphan faces at the cut strap tabs.
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components
a=f.ravel();b=np.roll(f,1,axis=1).ravel()
_,group=connected_components(coo_matrix((np.ones(len(a)),(a,b)),shape=(len(v),len(v))),directed=False)
f=f[group[f[:,0]]==np.bincount(group).argmax()]
shapes[3]=(v*[1,1,-1],f)
for id in [32,35,39,34,36,38]:
    v,f=ps[id]
    if id in (34,36,38):
        # Align the tilted shaft from the dominant parallel end faces. Use the circular bore, not the mesh origin.
        a,b,c=v[f].transpose(1,0,2)
        normals=np.cross(b-a,c-a);normals/=np.linalg.norm(normals,axis=1)[:,None]
        normals[normals[:,0]<0]*=-1
        x=normals[np.linalg.norm(normals-[.993,-.09,-.078],axis=1)<.001].mean(0)
        x/=np.linalg.norm(x)
        z=np.cross(x,[0,1,0]);z/=np.linalg.norm(z)
        v=v@np.array([x,np.cross(z,x),z]).T
        cs=circles(v,f)
        candidates=[a for a in cs if a[2]<9 and a[4]-a[3]>.5]
        if not candidates:candidates=cs
        a=min(candidates,key=lambda a:np.linalg.norm(a[:2]-np.mean(v,axis=0)[1:]))
        pivot=np.array([.5*(a[3]+a[4]),a[0],a[1]])
        fits.append(['T',id,'drum',*a,'','bore candidate'])
    else:
        # The thumb sleeves have no driven shaft. Use the documented installation frame.
        z=np.array([-.2932,-.2223,-.9298] if id==32 else [-.2099,-.4039,-.8904])
        z/=np.linalg.norm(z)
        y=np.array([-.2435,.9579,-.1523] if id==32 else [.0173,.909,-.4164])
        x=np.cross(z,y);x/=np.linalg.norm(x)
        ref=v if id==32 else np.vstack([ps[35][0],ps[39][0]])
        pivot=.5*((ref@np.array([x,y,-z]).T).min(0)+(ref@np.array([x,y,-z]).T).max(0))
        v=v@np.array([x,y,-z]).T
        # Open the volar side on the tip so the original skin remains visible.
        if id==32:f=f[(v[f,1]-pivot[1]).min(axis=1)>-3.]
    shapes[id]=((v-pivot)*[1,1,-1],f)
def csvout(path,rows):
    with path.open('w',encoding='utf-8',newline='') as fp:csv.writer(fp,lineterminator='\n').writerows(rows)
csvout(out/'Bores.csv',[['chain','id','pin','upMm','cadZmm','radiusMm','planeAmm','planeBmm','sampleCount','offsetMm','kind']]+fits)
(out/'chains.json').write_text(json.dumps(pins,indent=1))
names="instance,sourceMeshId,sourceLabel,side,region,role,parent,drivenBy,pivotLocalM,axisLocal,zeroDeg,sign,limitsDeg,strokeMm,meshLOD,material,allowedContact,disposition,verification".split(',')
ledger=[names]
for id,t in enumerate(table,1):
    name=f'H39_{id:02}'
    role='dorsal plate';parent='palm';signal='solved palm';axis='fixed';pivot='0 0 0';zero=0;limit='fixed';stroke='NA'
    status='adapted';contact='no hard contact';verified='registration and visual only'
    if id in mappings:
        role,pt,parent,signal,zero=mappings[id]
        axis='1 0 0';pivot='0 %.7f %.7f'%(pt[0]*.001,pt[1]*.001)
        limit='input 0..76 deg; dependent links solved'
        verified='paired bore fit; axial offset mm '+str(['cheeks inward 1.8',0,.06,0,-.06,0,.12][next(group.index(id) for group in groups if id in group)])
        if 'socket' in role:status='upper bosses retained, lower walls replaced by open saddle'
        else:status='retained'
    elif id in [30,31,33,37]:
        role={30:'wrist',31:'arm',33:'brace',37:'motor support'}[id]
        status='omitted: duplicate wrist or motor carrier incompatible with independent arm';verified='source only';parent='none';signal='none'
    elif id in [32,35,39]:
        role='thumb tip' if id==32 else 'thumb guide'
        parent='thumb distal' if id==32 else 'thumb proximal';signal='thumb segment frame'
        verified='fixed mount; cable illustrative'
    elif id in [34,36,38]:
        role='independent pulley';axis='1 0 0';parent='rail';signal='illustrative cable length';limit='free';stroke='measured per frame'
        verified='bore candidate; no force model'
    else:status='retained upper plate; lower mounting tabs removed'
    ledger.append([name,t['instance'].split('_')[-1],t['sourceLabel'],'R source; L offline reflection',t['regionHypothesis'],role,parent,signal,pivot,axis,round(zero,6),1,limit,stroke,'desktop/near/far' if id in shapes else 'source only',t['previewMaterial'],contact,status,verified])
csvout(docs/'Hand39Mapping.csv',ledger)
counts=[['id','level','vertices','triangles']]
def clustered(v,f,pitch):
    # Coarse visual LOD only. Preserve winding after clustering, average original
    # points in each cell. Never use a simplified surface for contact reports.
    _,idx=np.unique(np.rint(v/pitch),axis=0,return_inverse=True)
    idx=idx.ravel()
    points=np.column_stack([np.bincount(idx,weights=x)/np.bincount(idx) for x in v.T])
    tri=idx[f]
    tri=tri[(tri[:,0]!=tri[:,1])&(tri[:,0]!=tri[:,2])&(tri[:,1]!=tri[:,2])]
    _,first=np.unique(np.sort(tri,axis=1),axis=0,return_index=True)
    return points,tri[first]
for lod,ratio in enumerate([.39,.135,.045]):
    stream=(assets/('H39L'+str(lod)+'.bytes')).open('wb')
    def write(fmt,*data):stream.write(struct.pack('<'+fmt,*data))
    write('iii',3901,len(pins),len(shapes))
    for a in pins:write('7i22f',*a['ids'],a['yaw'],a['lateral'],*np.array(a['points']).flatten())
    for id,(v,f) in sorted(shapes.items()):
        ids,f=np.unique(f.flatten(),return_inverse=True)
        v=np.ascontiguousarray(v[ids]);f=np.ascontiguousarray(f.reshape(-1,3),dtype=np.int32)
        qty=min(len(f),max([174,88,48][lod],int(len(f)*ratio)))
        if qty<len(f):
            v,f=simplify.simplify(v,f,target_count=qty)
            if lod==2 and id>=32:
                v,f=clustered(v,f,4 if id in (34,36,38) else 2)
            if lod==1 and id in (34,36,38):v,f=clustered(v,f,2)
        assert np.all(np.isfinite(v)) and f.min()>=0 and f.max()<len(v)
        counts.append([id,lod,len(v),len(f)])
        write('iii',id,len(v),len(f))
        stream.write(np.array(v*.001,dtype='<f4').tobytes())
        stream.write(np.array(f[:,::-1],dtype='<i4').tobytes())
    stream.close()
    print(lod,sum(a[-1]for a in counts[1:] if a[1]==lod))
csvout(out/'Triangles.csv',counts)
