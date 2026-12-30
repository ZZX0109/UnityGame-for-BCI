"""Offline synthetic wrist-centre IK. No measured or native motion is imputed."""
import csv
import json
import hashlib
from pathlib import Path
import sys
import numpy as np
from scipy.optimize import least_squares
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'BiomechanicsLab'))
from arm_chain import pose,Profile,LIMITS

def allowed(held,table,owners,payload,known_reference,valid):
    return bool(valid and held and not table and owners==1 and known_reference and
                type(payload) in (float,int) and np.isfinite(payload) and 0<=payload<=50)

def build(source,output):
    rows=[json.loads(x) for x in source.read_text(encoding='utf-8-sig').splitlines()]
    output.mkdir(exist_ok=False)
    for args in [(True,False,2,.5,True,True),(True,True,1,.5,True,True),
                 (False,False,1,.5,True,True),(True,False,1,None,True,True),
                 (True,False,1,.5,False,True),(True,False,1,.5,True,False)]:
        assert not allowed(*args)
    assert allowed(True,False,1,0,True,True)
    p=Profile()
    q=np.radians([12.,15.,-10.,80.,0.,0.,0.])
    centre=pose(p,2,q)[0][2]
    idx=[0,1,3]
    frames=[]
    last=None
    prev_dq=None
    peak=0.
    with (output/'segments.csv').open('w',newline='') as f:
        log=csv.writer(f)
        log.writerow(['ms','sourceMs','holdId','stage','ikEstimated','wristErrorMm','minSingular','eligible','reason'])
        for r in rows:
            stage=('shared/table' if r['held'] else 'returned' if r['released'] else 'approach') if r['table'] else 'air'
            # Deliberately imposed synthetic load, not inferred from the cup proxy.
            if not allowed(r['held'],r['table'],1,.5,True,not r['fault'] and not r['open']):
                log.writerow([r['ms'],r['sourceMs'],r['holdId'],stage,False,'','',False,'pose only'])
                last=prev_dq=None
                continue
            target=centre+np.array([r['hand'][name] for name in 'zyx'])
            def fun(x):
                z=q.copy()
                z[idx]=x
                return pose(p,2,z)[0][2]-target
            fit=least_squares(fun,q[idx],bounds=LIMITS[idx].T,gtol=1e-12,ftol=1e-12,xtol=1e-12)
            err=np.linalg.norm(fit.fun)
            minsv=np.linalg.svd(fit.jac,compute_uv=False)[-1]
            if err>1e-5 or minsv<.005:
                raise ValueError('singular wrist centre at '+str(r['ms']))
            peak=max(peak,err)
            q[idx]=fit.x
            if last is not None:
                dt=(r['ms']-last[0])*.001
                assert abs(dt-.01)<1e-9
                dq=(q-last[1])/dt
                if prev_dq is not None:
                    ddq=(dq-prev_dq)/dt
                    frames.append(dict(t_s=r['ms']*.001,q_rad=q.tolist(),dq_rad_s=dq.tolist(),
                                       ddq_rad_s2=ddq.tolist(),support_n=3.))
                    assert len(frames)==1 or abs(frames[-1]['t_s']-frames[-2]['t_s']-.01)<1e-9
                prev_dq=dq
            last=r['ms'],q.copy()
            use=bool(frames and abs(frames[-1]['t_s']-r['ms']*.001)<1e-9)
            log.writerow([r['ms'],r['sourceMs'],r['holdId'],stage,True,1000*err,minsv,use,'synthetic' if use else 'warm-up'])
    assert frames
    (output/'trial.json').write_text(json.dumps(dict(schema='arm7-trial/1',origin='synthetic',side=2,payload_kg=.5,frames=frames)))
    (output/'provenance.json').write_text(json.dumps(dict(source=source.name,sha256=hashlib.sha256(source.read_bytes()).hexdigest(),
        ikEstimated=True,reference='wrist center, fixed neutral wrist and pronation, humeral twist -10 deg, warm-start elbow branch',
        imposed='tip mass 0.5 kg and support 3 N. No real load or elbow tracking. Reinitialise drive at segment start.',
        differences='backward, 2 samples warm-up; rate effective lag 5 ms, acceleration 10 ms',frames=len(frames),peak_m=peak),indent=2))
    print('IK',len(frames),peak)

if __name__=='__main__':
    build(Path(sys.argv[1]),Path(sys.argv[2]))
