"""R04–06. Gravity-balanced R6 elbow, independent delayed observer, no ports or physical data."""
import itertools
import sys
import subprocess
from pathlib import Path
import numpy as np
from .common import ROOT, require, table, digest
from .rehab import Supervisor, observe


def model():
    path=str(ROOT/'Tools/R6')
    if path not in sys.path:
        sys.path.insert(0,path)
    from exo import Plant, Profile, schedule
    return Plant,Profile,schedule


def exercise(mode,side,scale,signal='reach',fault='',seed=9411):
    Plant,Profile,schedule=model()
    require(mode in ('none','fixed','need'),'controller')
    require(side in ('L','R') and scale in (.86,1.,1.16),'profile')
    require(signal in ('reach','step','reverse','zero','disturb','match'),'signal')
    require(fault in ('','jam','loss','cancel','stale','disconnect','feedback','wrong_side'),'fault')
    limb=Plant(Profile.size(scale),mode,side,device_side=side,elbow_only=True)
    supervision=Supervisor()
    noise=np.random.default_rng(seed)
    baseline=limb.rest.copy()
    other=Plant(Profile.size(scale),'none','L' if side=='R' else 'R',
                device_side='L' if side=='R' else 'R',elbow_only=True)
    samples=[(0,limb.q.copy())]
    onset=1000 if fault or signal=='reverse' else None
    preset=[]
    frames=[]
    stop=None
    latest=baseline.copy()
    positive=negative=peak=0.
    worst=(0.,0)
    measured_step=None
    for k in range(301):
        ms=k*10
        goal,intent=schedule(limb,'lift',k,.55)
        goal[0]=baseline[0]
        intent[0]=0.
        if signal=='match':
            g,u=schedule(other,'lift',k,1.)
            require(other.step(k,g,u),'reference')
            goal[1]=other.q[1]
            intent[1]=.55*limb.spring[1]*(goal[1]-baseline[1])
        if signal=='step':
            goal[1]=baseline[1]+(.21 if ms>=300 else 0.)
            intent[1]=.55*limb.spring[1]*(goal[1]-baseline[1])
        elif signal=='zero':
            intent[:]=0.
        elif signal=='reverse' and ms>=1000:
            intent[1]=-abs(intent[1])
        preset.append((ms,goal.tolist(),intent.tolist()))
        now=ms>=1000
        live=not (now and fault=='disconnect')
        raw=limb.q+noise.normal(0,.00035,2)-np.sign(limb.omega)*.0006
        latest=np.where(abs(raw-latest)<.001,latest,raw)
        if not (now and fault=='stale'):
            samples.append((ms,latest.copy()))
        arrived,reading=samples[max(0,len(samples)-3)]
        sensed=observe(reading,'sensor_sim').copy()
        if now and fault=='feedback':sensed[1]+=.12
        before=limb.q.copy()
        loss=fault in ('loss','wrong_side') and now
        # A repeated sensor stamp is not a fresh authority to actuate. Let the
        # joint coast until the existing R6 freshness check expires at age >50.
        repeated=bool(frames and ms>20 and arrived==frames[-1]['arrived_ms'])
        if supervision.tick(ms,live,'side' if fault=='wrong_side' and now else None):
            stop=supervision.stop[1]
            limb.freeze(stop)
        elif repeated and ms-arrived>50:
            stop='stale'
            limb.freeze(stop)
        elif live and not repeated:
            # The disturbing impulse changes momentum, never the pose or the reference.
            if signal=='disturb' and k==100:limb.omega[1]-=.25
            ok=limb.step(k,goal,intent,arrival=arrived,
                         cancel_at=1000 if fault=='cancel' else None,valid=not loss,
                         stuck=now and fault=='jam',sensor=sensed)
            if not ok:
                stop=limb.stop
        else:
            # No controller updates. Integrate freely under damping and the original spring.
            limb.user.fill(0)
            limb.aid.fill(0)
            limb.omega+=.01*(-limb.damping*limb.omega-limb.spring*(limb.q-limb.rest))/limb.inertia
            limb.q+=.01*limb.omega
        if measured_step is None and ms>=1000:
            measured_step=before[1]
        work=float((limb.q[1]-before[1])*limb.aid[1])
        positive+=max(0.,work)
        negative+=min(0.,work)
        peak=max(peak,float(abs(limb.aid[1])))
        error=float(np.linalg.norm(limb.geometry(goal)[1]-limb.geometry(limb.q)[1])*1000)
        if error>worst[0]: worst=(error,ms)
        require(limb.q[0]==baseline[0] and limb.aid[0]==0,'shoulder_leak')
        frames.append(dict(ms=ms,arrived_ms=arrived,goal_rad=float(goal[1]),sensor_rad=float(sensed[1]),
            actual_model_rad=float(limb.q[1]),active_nm=float(limb.user[1]),assist_nm=float(limb.aid[1]),
            work_j=work,error_mm=error,stop=stop,physical_measurement=None))
        if stop:break
    require(np.allclose([positive,negative],limb.work,atol=1e-10,rtol=0),'work_balance')
    if stop: require(not any(limb.aid) and not any(limb.user),'active_after_stop')
    return dict(mode=mode,side=side,scale=scale,seed=seed,signal=signal,fault=fault,scheduled=digest(preset),
        injected_ms=onset,detected_ms=ms if stop else None,reason=stop,peak_nm=peak,positive_j=positive,
        negative_j=negative,on_ms=limb.on_ms,end_mm=error,worst_mm=worst[0],worst_ms=worst[1],
        movement_to_stop_rad=float(limb.q[1]-measured_step) if stop and measured_step is not None else None,
        feedback_age_ms=ms-arrived,independent_hardware=False),frames


def suite(folder):
    require(not folder.is_relative_to(ROOT) and not folder.exists(),'external_only')
    folder.mkdir(parents=True)
    revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    results=[]
    for side,size,signal in itertools.product(('L','R'),(.86,1.,1.16),('reach','step','reverse','zero','disturb','match')):
        pairs=[]
        for mode in ('none','fixed','need'):
            metrics,frames=exercise(mode,side,size,signal)
            pairs.append(metrics['scheduled'])
            results.append(dict(revision=revision,**metrics))
            table(folder/f'{side}-{size}-{signal}-{mode}.csv',frames)
        require(len(set(pairs))==1,'preset_mismatch')
    for side,fault in itertools.product(('L','R'),('jam','loss','cancel','stale','disconnect','feedback','wrong_side')):
        metrics,frames=exercise('need',side,1.,fault=fault)
        require(metrics['reason'] and 1000<=metrics['detected_ms']<=1060,'fault_response')
        results.append(dict(revision=revision,**metrics))
        table(folder/f'{side}-{fault}.csv',frames)
    table(folder/'comparison.csv',results)
    print(len(results),'started',sum(bool(r['reason']) for r in results),'locked')


if __name__=='__main__':
    suite(Path(sys.argv[1]).resolve())
