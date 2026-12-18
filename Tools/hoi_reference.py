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

def audit(folder):
    archive=folder/"events.ndjson"
    if not archive.exists():
        import gzip
        raw=gzip.open(str(archive)+".gz","rt",encoding="utf-8-sig")
    else: raw=archive.open(encoding="utf-8-sig")
    rows=defaultdict(list)
    # Keep only the captured mesh steps. Multi-turn trials are hundreds of MB.
    captured={int(path.name.split("-",1)[0]) for path in (folder/"captures").glob("*-Left.obj")}
    with raw:
        for line in raw:
            if '"kind":"skin"' not in line:
                continue
            r=json.loads(line)
            if r['step'] not in captured:
                continue
            if r.get("kind")=="skin" and r["valid"]:
                rows[r["step"],r["hand"],r["id"]].append(r)
    dest=folder/"reference.csv"
    with dest.open("w",newline="") as fp:
        out=csv.writer(fp)
        out.writerow("step frame event hand digit online_mm vertex_mm nearest_triangle_sample_mm ray_intersections verdict object_id".split())
        for item in sorted((folder/"captures").glob("*.obj")):
            prefix,target=item.stem.rsplit("-",1)
            if not target.isdigit(): continue
            step,frame,seq,event=prefix.split("-",3)
            v,f=mesh(item)
            scene=o.t.geometry.RaycastingScene()
            scene.add_triangles(o.core.Tensor(v),o.core.Tensor(f))
            for h,name in enumerate(("Left","Right")):
                path=item.with_name(item.name.removesuffix("-"+target+".obj")+"-"+name+".obj")
                a,b=mesh(path)
                tri=a[b]
                # Open triangle soup. No inside/outside classification. Test all edges against the wall.
                ends=np.roll(tri,-1,axis=1)
                rays=np.concatenate([tri,ends-tri],axis=-1).reshape(-1,6)
                hits=scene.cast_rays(o.core.Tensor(rays))["t_hit"].numpy()
                n=int(np.count_nonzero((hits>=0)&(hits<=1)))
                samples=np.concatenate([a,((tri+ends)*.5).reshape(-1,3),tri.mean(axis=1)])
                dist=scene.compute_distance(o.core.Tensor(samples)).numpy()*1000
                for row in rows[int(step),h,int(target)]:
                    idx=row["vertex"]
                    point=np.array([row["finger"][k] for k in "xyz"])
                    err=np.linalg.norm(point-a[idx])*1000
                    value=float(dist[idx])
                    gap=row["gap"]*1000
                    verdict="unmatched" if err>.1 else "uncertain" if gap<0 or abs(value-1)<.2 else ("touch" if value<=1 else "air")
                    out.writerow([step,frame,event,name,row["digit"],round(gap,5),round(value,5),round(float(dist.min()),5),n,verdict,target])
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
