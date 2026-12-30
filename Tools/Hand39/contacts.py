"""Review Unity world-space triangles. No use of BVH overlap as a depth."""
import numpy as np
from pathlib import Path
import csv, fcl, sys, struct, collections, itertools

def load(file):
    data=file.read_bytes()
    k=0
    while k<len(data):
        n,=struct.unpack_from('<i',data,k);k+=4
        name=data[k:k+n].decode()
        k+=n
        nv,nf=struct.unpack_from('<ii',data,k);k+=8
        v=np.frombuffer(data,'<f4',nv*3,k).reshape(-1,3).astype('d')*1000;k+=nv*12
        f=np.frombuffer(data,'<i4',nf*3,k).reshape(-1,3);k+=nf*12
        if not nf:continue
        v,inv=np.unique(v,axis=0,return_inverse=True)
        f=inv.reshape(-1)[f]
        f=f[(f[:,0]!=f[:,1])&(f[:,1]!=f[:,2])&(f[:,2]!=f[:,0])]
        used,inv=np.unique(f,return_inverse=True)
        # use only vertices referenced by the rendered submeshes
        yield name,(v[used],inv.reshape(-1,3).astype('i'))

def site(a):
    if a.startswith('D'):return a[:2]
    if a.startswith('Thumb'):return 'thumb'
    if a.startswith('Cable'):return 'thumb'
    if a.startswith('H39_'):
        i=int(a[4:])
        if i==3:return 'plate'
        for j,ids in enumerate(((1,2,4,5,6,7,8),(11,16,18,19,20,23,24),(9,10,12,13,14,15,17),(21,22,25,26,27,28,29))):
            if i in ids:return 'D'+str(j)
        return 'thumb'
    return a[:3]

def classify(a,b):
    if a.startswith('skin') or b.startswith('skin'):
        hardware=b if a.startswith('skin') else a
        if hardware.startswith(('Q39','skin')):return None
        return 'lining' if any(k in hardware for k in ('liner','pad','lining','strap','soft')) else 'skin'
    if a.startswith('Q39') or b.startswith('Q39'):
        return 'target' if not (a.startswith('Q39') and b.startswith('Q39')) else None
    if site(a)==site(b):return 'local_joint_review'
    if site(a)=='plate' or site(b)=='plate':return 'mount_review'
    return 'cross'

def inspect(file):
    geometry=dict(load(file))
    ids=list(geometry)
    lo=np.array([v.min(0) for v,f in geometry.values()])
    hi=np.array([v.max(0) for v,f in geometry.values()])
    models=[]
    for v,f in geometry.values():
        model=fcl.BVHModel();model.beginModel(len(f),len(v));model.addSubModel(v,f);model.endModel()
        models.append(fcl.CollisionObject(model))
    req=fcl.CollisionRequest(num_max_contacts=1024,enable_contact=True)
    distance=fcl.DistanceRequest()
    gaps=collections.defaultdict(lambda:(float('inf'),'',''))
    hits=[]
    for j in range(len(ids)):
        lower=np.linalg.norm(np.maximum(np.maximum(lo[j]-hi[:j],lo[:j]-hi[j]),0),axis=1)
        for i in lower.argsort():
            a,b=ids[i],ids[j];kind=classify(a,b)
            if not kind:continue
            if lower[i]>gaps[kind][0]:continue
            if lower[i]==0:
                result=fcl.CollisionResult()
                n=fcl.collide(models[i],models[j],req,result)
                if n:
                    hits.append((file.stem,kind,a,b,n))
                    gaps[kind]=(0,a,b);continue
            if gaps[kind][0]>0:
                d=fcl.distance(models[i],models[j],distance,fcl.DistanceResult())
                if d>=0 and d<gaps[kind][0]:gaps[kind]=(d,a,b)
    return hits,[(file.stem,k,*v) for k,v in gaps.items()]

def main(folder):
    names=sorted(folder.glob('*.geo'))
    assert names
    with (folder/'hits.csv').open('w',newline='') as fp,(folder/'distances.csv').open('w',newline='') as fout:
        log=csv.writer(fp);log.writerow(['pose','kind','a','b','trianglePairsCapped1024'])
        gap=csv.writer(fout);gap.writerow(['pose','kind','surfaceGapMm','a','b'])
        from concurrent.futures import ProcessPoolExecutor
        with ProcessPoolExecutor(max_workers=4) as pool:
            for hits,gaps in pool.map(inspect,names):
                log.writerows(hits);gap.writerows(gaps);fp.flush()
    print('frames',len(names))
if __name__=='__main__':main(Path(sys.argv[1]))
