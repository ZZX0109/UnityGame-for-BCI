"""Independent array FK from raw URDF and verification against the held-out clip."""
import numpy as np
import json,sys,csv,xml.etree.ElementTree as et
from pathlib import Path
from hashlib import sha256
def rot(a,t):
    x,y,z=a
    k=np.array([[0,-z,y],[z,0,-x],[-y,x,0]])
    return np.eye(3)+np.sin(t)[...,None,None]*k+(1-np.cos(t)[...,None,None])*(k@k)
def vec(v):return np.fromstring(v,sep=' ')
def assess(results,urdf):
    tree=et.parse(urdf)
    data=list(csv.DictReader((results/'ab.csv').open()))
    summary=[]
    for method in 'AB':
        rows=[r for r in data if r['method']==method]
        valid=[r for r in rows if r['mode']]
        frames=np.array([int(r['frame']) for r in valid])
        hold=frames<480
        angles={n:np.array([float(r[n]) for r in valid]) for n in valid[0] if n.startswith('right_')}
        transforms={'right_hand_base':(np.zeros(3),np.eye(3))}
        for j in tree.findall('joint'):
            link=j.find('child').get('link')
            p,r=transforms[j.find('parent').get('link')]
            o=j.find('origin')
            p=p+r@vec(o.get('xyz'))
            for k in (2,1,0):r=r@rot(np.eye(3)[k],vec(o.get('rpy'))[k])
            if j.get('type')!='fixed':
                m=j.find('mimic')
                a=angles[j.get('name')] if m is None else angles[m.get('joint')]*float(m.get('multiplier'))+float(m.get('offset','0'))
                lim=j.find('limit')
                assert np.isfinite(a).all() and a.min()>=float(lim.get('lower'))-1e-6 and a.max()<=float(lim.get('upper'))+1e-6
                r=r@rot(vec(j.find('axis').get('xyz')),a)
            transforms[link]=p,r
        def pad(n):
            p,r=transforms['right_'+n+'_force_sensor']
            return p+r@np.array([0,.001,-.005])
        gap=np.linalg.norm(pad('index')-pad('thumb'),axis=1)*1000-12
        delta=max(abs(gap-np.array([float(r['gap'])*1000 for r in valid])))
        assert delta<.003,delta
        # From the independent test generator schedule, not optimizer output
        c=np.clip(.49-.485*np.cos(frames*.029)+.023*np.sin(frames*.089),0,1)
        ref=64*(1-c)
        mid=hold&(ref>8)&(ref<56)
        plateau=np.array([gap[(frames>=480+56*i+32)&(frames<480+56*(i+1))] for i in range(5)])
        e=abs(gap-ref)
        cost=np.array([float(r['microseconds']) for r in valid])[hold]
        summary.append(dict(method=method,heldout_n=int(hold.sum()),middle_n=int(mid.sum()),middle_mae_mm=e[mid].mean(),
          worst_frame=int(frames[hold][e[hold].argmax()]),worst_mm=e[hold].max(),min_gap_mm=gap[hold].min(),
          overlap_mm=max(0,-gap[hold].min()),mean_plateau_sd_mm=plateau.std(axis=1).mean(),
          limited=sum(bool(r['limits']) for r in valid if int(r['frame'])<480),mean_us=cost.mean(),p95_us=np.percentile(cost,95),
          invalid=len(rows)-len(valid),fallback=sum('fallback' in r['status'] for r in valid),fk_max_delta_mm=delta,
          levels_mm='|'.join('%.4f'%x for x in plateau.mean(axis=1))))
    with (results/'summary.csv').open('w',newline='') as f:
        w=csv.DictWriter(f,fieldnames=summary[0]);w.writeheader();w.writerows(summary)
    print((results/'summary.csv').read_text())
def inspect(path,out):
    import h5py
    with h5py.File(path,'r') as f:
        names=[x.decode() for x in f['robot/joint_names'][()]]
        ts=f['time/timestamp_ns'][()]
        q=f['robot/qpos'][()]
        core=dict(hash=sha256(path.read_bytes()).hexdigest(),keys=list(f),shape=q.shape,order=names,
          frame_valid=int(f['frame_valid'][()].sum()),median_step_ns=int(np.median(np.diff(ts))),
          right=[dict(column=i,name=n,min=float(q[:,i].min()),max=float(q[:,i].max())) for i,n in enumerate(names) if n.startswith('right_')],
          units=str(dict(f['robot/qpos'].attrs)),status='INSPECT_ONLY: no declared qpos units or pitch-to-yaw axis calibration')
        assert np.all(np.diff(ts)>0) and np.all(np.isfinite(q))
        (out/'fruit.json').write_text(json.dumps(core,indent=2))
if __name__=='__main__':
    out=Path(sys.argv[1]);assess(out,Path(sys.argv[2]))
    if len(sys.argv)>3:inspect(Path(sys.argv[3]),out)
