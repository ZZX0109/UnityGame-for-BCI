"""Python 3.12, Open3D 0.19 CPU, numpy 1.26.4. Independent of C# projection."""
import csv, json, sys, hashlib, os, importlib.util
from pathlib import Path
from collections import defaultdict
base=Path(__file__).resolve().parents[1]
root=Path(os.environ.get("NEURALIFE_HOI_QA",base.parent/"offline-qa"))
if root.exists():
    sys.path.insert(0,str(root))
import numpy as np
if root.exists() and os.name=="nt":
    dll=os.add_dll_directory(str(root/"open3d"))
    file=next((root/"open3d/cpu").glob("pybind*.pyd"))
    spec=importlib.util.spec_from_file_location("open3d.cpu.pybind",file)
    o=importlib.util.module_from_spec(spec)
    spec.loader.exec_module(o)
else:
    import open3d as o
    assert o.__version__=="0.19.0"

def mesh(file):
    v=[]; f=[]
    for l in file.open():
        if l.startswith("v "): v.append(l.split()[1:])
        if l.startswith("f "): f.append(l.split()[1:])
    return np.asarray(v,np.float32),np.asarray(f,np.uint32)-1

def surface(vertices,faces):
    scene=o.t.geometry.RaycastingScene()
    scene.add_triangles(o.core.Tensor(vertices),o.core.Tensor(faces))
    tri=vertices[faces]
    ends=np.roll(tri,-1,axis=1)
    rays=np.concatenate([tri,ends-tri],axis=-1).reshape(-1,6)
    return scene,o.core.Tensor(rays)

def edge_inset(frame,rays):
    """Maximum inset of crossing skin segments in the outer polygonal prism.
    Includes the open cavity, so this is not wall thickness or contact force.
    """
    if not len(rays):
        return 0.
    centre,axis,normals,radius,half_height,_=frame
    # At a point the minimum signed distance to all outer planes is
    # concave along a segment. Its maximum need not be at either vertex.
    planes=np.vstack((normals,axis,-axis))
    limits=np.r_[np.full(len(normals),radius),half_height,half_height]
    base=limits-(rays[:,:3]-centre)@planes.T
    change=rays[:,3:]@planes.T
    def depth(t):
        return (base-change*t[:,None]).min(axis=1)
    lo=np.zeros(len(rays))
    hi=np.ones(len(rays))
    for _ in range(40):
        a,b=(2*lo+hi)/3,(lo+2*hi)/3
        rising=depth(a)<depth(b)
        lo,hi=np.where(rising,a,lo),np.where(rising,hi,b)
    return round(float(depth((lo+hi)*.5).max(initial=0)*1000),5)


def edge_hits(source,target,frame=None,profile=None):
    # Open triangle soups. Directed counts are neither depths nor contact events.
    hits=target[0].cast_rays(source[1])["t_hit"].numpy()
    mask=(hits>=0)&(hits<=1)
    if frame is not None:
        profile['crossing_edge_outer_inset_mm']=edge_inset(frame,source[1].numpy()[mask])
    return int(np.count_nonzero(mask))

def vessel_frame(vertices,initial):
    wall=initial["wall"]
    radius=initial["dimensions"]["x"]/2
    half_height=(initial["dimensions"]["y"]-wall)/2
    # HoiRecorder exports the base first, then 32 Unity cube meshes.
    panels=vertices[-32*24:].astype(np.float64).reshape(32,24,3)
    centres=panels.mean(axis=1)
    centre=centres.mean(axis=0)
    normals=(centres-centre)/(radius-wall/2)
    axis=np.cross(normals[0],normals[8])
    axis/=np.linalg.norm(axis)
    if axis@(centre-vertices[:-32*24].mean(axis=0))<0:
        axis=-axis
    # Reject stale dimensions, changed topology or a reordered export.
    offsets=panels-centres[:,None,:]
    if not (np.allclose(np.linalg.norm(normals,axis=1),1,atol=1e-5)
            and np.allclose(np.roll(normals,-1,axis=0),np.cos(np.pi/16)*normals+
                            np.sin(np.pi/16)*np.cross(axis,normals),atol=1e-5)
            and np.allclose(abs(offsets@axis),half_height,atol=1e-6)
            and np.allclose(abs(np.einsum("ijk,ik->ij",offsets,normals)),wall/2,atol=1e-6)
            and np.allclose(abs(np.einsum("ijk,ik->ij",offsets,np.cross(axis,normals))),
                            radius*np.tan(np.pi/32),atol=1e-6)):
        raise ValueError("Unexpected vessel panel geometry")
    return centre,axis,normals,radius,half_height,wall

def vessel_vertices(frame,skin):
    """Count baked vertices in the 32-panel wall vs inside its open cavity.
    Snapshot only: entering via the rim is possible. Ignore the bottom disk.
    """
    centre,axis,normals,radius,half_height,wall=frame
    points=skin-centre
    heights=points@axis
    inward=radius-(points@normals.T).max(axis=1)
    inside=(abs(heights)<half_height)&(inward>0)
    shell=inside&(inward<wall)
    cavity=inside&~shell
    return dict(wall_vertices=int(shell.sum()),cavity_vertices=int(cavity.sum()),
                max_inward_from_outer_face_mm=round(float(inward[inside].max(initial=0)*1000),5),
                max_cavity_below_rim_mm=round(float((half_height-heights[cavity]).max(initial=0)*1000),5))

def stream_probe(cup,jug,models):
    """Candidate gravity path for the desktop lab, including rejected poses.
    World -Y, distance to triangles at <=0.5 mm intervals. Does not infer flow.
    """
    centre,n,_,_,half,_=cup
    mouth,a,_,radius,h,_=jug
    down=np.array([0.,-1.,0.])
    radial=down-a*(down@a)
    if np.linalg.norm(radial)<1e-6 or down@n>=-.001:
        return None
    outlet=mouth+h*a+radius*radial/np.linalg.norm(radial)
    offset=centre+half*n-outlet
    length=offset@n/(down@n)
    if not 0<length<=2:
        return None
    points=outlet+np.linspace(0,length,int(np.ceil(length/.0005))+1)[:,None]*down
    samples=o.core.Tensor(points.astype(np.float32))
    row=dict(to_plane_mm=round(float(length*1000),4),
             off_centre_mm=round(float(np.linalg.norm(offset-length*down)*1000),4))
    for side,model in zip(("Left","Right"),models):
        row[side+"_axis_to_skin_mm"]=round(1000*float(model[0].compute_distance(samples).numpy().min()),4)
    return row

def audit(folder):
    archive=folder/"events.ndjson"
    if not archive.exists():
        import gzip
        raw=gzip.open(str(archive)+".gz","rt",encoding="utf-8-sig")
    else: raw=archive.open(encoding="utf-8-sig")
    rows=defaultdict(list)
    vessels={}
    # Keep only the captured mesh steps. Multi-turn trials are hundreds of MB.
    captured={int(path.name.split("-",1)[0]) for path in (folder/"captures").glob("*-Left.obj")}
    with raw:
        for line in raw:
            if '"kind":"initial"' in line:
                initial=json.loads(line)
                if initial.get("wall",0)>0:
                    vessels[initial["id"]]=initial
                continue
            if '"kind":"skin"' not in line:
                continue
            r=json.loads(line)
            if r['step'] not in captured:
                continue
            if r.get("kind")=="skin" and r["valid"]:
                rows[r["step"],r["hand"],r["id"]].append(r)
    dest=folder/"reference.csv"
    previous=None
    crossings={}
    profiles={}
    probes={}
    with dest.open("w",newline="") as fp:
        out=csv.writer(fp)
        out.writerow("step frame event hand digit online_mm vertex_mm nearest_triangle_sample_mm ray_intersections verdict object_id".split())
        for item in sorted((folder/"captures").glob("*.obj")):
            prefix,target=item.stem.rsplit("-",1)
            if not target.isdigit(): continue
            step,frame,seq,event=prefix.split("-",3)
            v,f=mesh(item)
            prop=surface(v,f)
            if prefix!=previous:
                previous=prefix
                frames={}
                hands=[mesh(item.with_name(prefix+"-"+side+".obj")) for side in ("Left","Right")]
                models=[surface(*hand) for hand in hands]
                crossings[prefix]={"Left-Right":edge_hits(models[0],models[1]),
                                   "Right-Left":edge_hits(models[1],models[0])}
            if int(target) in vessels:
                frames[int(target)]=vessel_frame(v,vessels[int(target)])
                if int(target)==602 and 601 in frames and event in ("both","pour","outside","occluded"):
                    probes[prefix]=stream_probe(frames[601],frames[602],models)
            for h,name in enumerate(("Left","Right")):
                a,b=hands[h]
                if int(target) in vessels:
                    profiles.setdefault(prefix,{})[name+"-"+target]=vessel_vertices(frames[int(target)],a)
                tri=a[b]
                ends=np.roll(tri,-1,axis=1)
                n=edge_hits(models[h],prop,frames.get(int(target)),profiles.get(prefix,{}).get(name+"-"+target))
                crossings[prefix][name+"-"+target]=n
                crossings[prefix][target+"-"+name]=edge_hits(prop,models[h])
                samples=np.concatenate([a,((tri+ends)*.5).reshape(-1,3),tri.mean(axis=1)])
                dist=prop[0].compute_distance(o.core.Tensor(samples)).numpy()*1000
                for row in rows[int(step),h,int(target)]:
                    idx=row["vertex"]
                    point=np.array([row["finger"][k] for k in "xyz"])
                    err=np.linalg.norm(point-a[idx])*1000
                    value=float(dist[idx])
                    gap=row["gap"]*1000
                    verdict="unmatched" if err>.1 else "uncertain" if gap<0 or abs(value-1)<.2 else ("touch" if value<=1 else "air")
                    out.writerow([step,frame,event,name,row["digit"],round(gap,5),round(value,5),round(float(dist.min()),5),n,verdict,target])
    (folder/"crossings.json").write_text(json.dumps(crossings,indent=2))
    (folder/"vessels.json").write_text(json.dumps(profiles,indent=2))
    (folder/"stream_probes.json").write_text(json.dumps(probes,indent=2))
    print(dest)
    files=[archive if archive.exists() else Path(str(archive)+".gz"),*sorted((folder/"captures").glob("*"))]
    hashes={}
    for f in files:
        if f.is_file():
            with f.open("rb") as stream:
                hashes[str(f.relative_to(folder))]=hashlib.file_digest(stream,"sha256").hexdigest()
    (folder/"sha256.json").write_text(json.dumps(hashes,indent=2))

if __name__=='__main__':
    for arg in sys.argv[1:]:
        audit(Path(arg))
