"""Paired synthetic limb studies. No clinical parameters. O06 O07 O09 O11–13 O18."""
import math
import sys
import itertools
import numpy as np
from .common import ROOT, require, table, save


def observe(value,origin):
    require(origin=='sensor_sim' and np.isfinite(value).all(),'feedback_provenance')
    return np.asarray(value)


class Supervisor:
    """Independent simulation clock. Continues ticking while the controller is silent."""
    def __init__(self):
        self.last=0
        self.stop=None

    def tick(self,ms,alive,reason=None):
        if not self.stop:
            if reason or ms-self.last>50:
                self.stop=(ms,reason or 'watchdog')
            elif alive:
                self.last=ms
        return self.stop


def closed_loop(axes=1,policy='need',signal='step',fault='',hold=False,seed=17):
    require(axes in (1,2,5) and policy in ('none','fixed','need','passive'),'policy')
    rng=np.random.default_rng(seed)
    supervisor=Supervisor()
    q=np.zeros(axes)
    u=np.zeros(axes)
    seen=[q.copy() for _ in range(3)]
    work=np.zeros(axes)
    neg=np.zeros(axes)
    worst=np.zeros(axes)
    stall=np.zeros(axes)
    injected=1000 if fault else None
    intervened=[]
    stop_at=None
    peak=0.
    over=0.
    log=[]
    for k in range(250):
        ms=k*10
        goal=np.linspace(.52,.72,axes)*int(signal=='constant' or k>=20)
        if signal=='reverse' and k>=100:
            goal*=-1
        # Independent noisy position samples with lag, dead zone and hysteresis.
        measured=q+rng.normal(0,.0007,axes)-np.sign(u)*.001
        seen.append(np.where(abs(measured-seen[-1])<.0015,seen[-1],measured))
        obs=observe(seen[-4],'sensor_sim')
        live=bool(fault and ms>=injected)
        alive=not(live and fault=='disconnect')
        reason=fault if live and fault!='disconnect' else None
        if signal=='reverse' and k>=100:
            reason='reverse'
        if supervisor.tick(ms,alive,reason) and stop_at is None:
            stop_at=q.copy()
        effort=np.where(goal>0,.14*(goal-obs),0.) if policy!='passive' and signal!='zero' else np.zeros(axes)
        e=goal-obs
        attempted=(effort>.002)&(e>.025)
        stall=np.where(attempted&(abs(u)<.42),stall+1,0)
        assist=np.zeros(axes)
        if policy=='fixed':
            assist=np.where(attempted,.07,0.)
        elif policy=='passive':
            assist=.46*e-.04*u
        elif policy=='need':
            assist=np.where(stall>=6,.52*e-.045*u,0.)
        assist=np.clip(assist,-.24,.24)
        if supervisor.stop or not alive:
            effort*=0
            assist*=0
        if np.any(assist):
            intervened.append(ms)
        peak=max(peak,max(abs(assist)))
        # Disturbance, inertia and damping are plant properties, never reference writes.
        load=.07 if signal=='disturb' and 70<k<100 else 0.
        accel=(effort+assist-.08*u-.065*q-load)/.024
        u+=accel*.01
        if live and fault=='jam':
            u*=0.
        if supervisor.stop:
            u*=.72
        dq=.01*u
        q+=dq
        work+=np.maximum(0,assist*dq)
        neg+=np.minimum(0,assist*dq)
        worst=np.maximum(worst,abs(goal-q))
        over=max(over,max(q-goal))
        log.append(dict(ms=ms,q=q.tolist(),obs=obs.tolist(),command=assist.tolist(),
                        preset=effort.tolist(),target=goal.tolist(),stopped=bool(supervisor.stop)))
    stop=supervisor.stop
    return dict(axes=axes,policy=policy,signal=signal,fault=fault,loaded=hold,
                injected_ms=injected,detected_ms=stop[0] if stop else None,
                stop_ms=stop[0] if stop else None,reason=stop[1] if stop else None,
                action=('support_lost' if fault=='power' and hold else
                        'retain_support' if hold else 'brake') if stop else None,
                residual_rad=None if stop_at is None else float(np.linalg.norm(q-stop_at)),
                end_rad=q.tolist(),peak_nm=float(peak),overshoot_rad=float(over),
                worst=int(np.argmax(worst)),max_error=worst.tolist(),error=(goal-q).tolist(),
                intervention_ms=10*len(intervened),first_ms=intervened[0] if intervened else None,
                withdrawal_ms=intervened[-1]+10 if intervened and intervened[-1]<2490 else None,
                positive_j=work.tolist(),negative_j=neg.tolist()),log


def compensation(hand,arm,trunk,theta,reach):
    if trunk is None or theta is None:
        return None
    turn=np.array([[math.cos(theta),0,math.sin(theta)],[0,1,0],[-math.sin(theta),0,math.cos(theta)]])
    rotation=(turn-np.eye(3))@np.asarray(reach)
    residual=np.asarray(hand)-arm-trunk-rotation
    return dict(arm=arm,translation=trunk,rotation=rotation.tolist(),residual=residual.tolist())


def study(out,full=False):
    sys.path.insert(0,str(ROOT/'Tools/R6'))
    from coupled import run,scene,andy
    from links import x04,x05
    from trial import finite
    cases=[]
    for a,b in itertools.product((.72,.80,.88),(.86,1.,1.16)):
        cases.append((f'high-{a}-{b}',dict(target='high',strength=a,scale=b,offset=0.,tilt=0.,phase=0.)))
    for seed in (82068,82070,92317,92318,92319,*range(91000,91300 if full else 91003)):
        cases.append((str(seed),scene(seed)))
    records=[]
    for name,case in cases:
        for mode in ('none','fixed','need','bounded','trim','settle','fast'):
            tr=[]
            r=run(case,mode,trace=tr)
            records.append(dict(case=name,mode=mode,**case,**{k:v for k,v in r.items() if k!='tilt'},
                negative_j=float(tr[-1]['work'][1]),first_fault_ms=tr[-1]['ms'] if r['reason'] else None))
    table(out/'shoulder.csv',records)
    loops=[]
    for axes,mode,signal in itertools.product((1,2,5),('none','fixed','need','passive'),
                                               ('zero','step','constant','reverse','disturb')):
        r,log=closed_loop(axes,mode,signal)
        loops.append(r)
        if axes==5 and signal=='step':
            save(out/('loop-'+mode+'.json'),log)
    for problem,loaded in itertools.product(('jam','power','overload','disconnect','reference','cancel'),(False,True)):
        r,log=closed_loop(5,'need','step',problem,loaded)
        loops.append(r)
        if loaded:
            save(out/('fault-'+problem+'.json'),log)
    table(out/'loops.csv',loops)
    examples=[dict(subject='synthetic',target='high',passive=i,lift_s=1+i*.2,shoulder_deg=30,trunk_m=.04)
              for i in (0,1)]
    table(out/'andy.csv',examples)
    # Existing reader expects plain UTF-8 without BOM.
    path=out/'andy.csv'
    path.write_bytes(path.read_bytes().removeprefix(b'\xef\xbb\xbf'))
    save(out/'andy-pair.json',andy(path))
    paired=[]
    for turn,lean in [(0,0),(0,.05),(.2,0)]:
        reach=[0,0,.3]
        hand=[.1,0,0]
        trunk=[lean,0,0]
        rot=compensation(hand,[0,0,0],trunk,turn,reach)['rotation']
        arm=(np.asarray(hand)-trunk-rot).tolist()
        paired.append(compensation(hand,arm,trunk,turn,reach))
    save(out/'compensation.json',paired)
    transfer=[]
    for f in (x04,x05):
        for seed in range(1,6):
            obj=f(seed=seed)
            transfer.append(dict(task=f.__name__,seed=seed,terminal=str(obj.terminal)))
    save(out/'r6-links.json',transfer)
    return {mode:sum(r['ok'] for r in records if r['mode']==mode and r['case'].startswith('high'))
            for mode in ('trim','settle','fast','bounded')}
