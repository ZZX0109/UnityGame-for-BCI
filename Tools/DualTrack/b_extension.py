"""Predeclared B7 follow-up. See B_PROTOCOL.md at 518eb5fb. O04–08/11–13/15–17."""
from dataclasses import replace
from itertools import product
from pathlib import Path
import sys
import time
import numpy as np
from .common import ROOT, require, pose, save, table, freeze
from .b_design import KEYS, landmarks, register, cell, nominal, MECH, configurations
from .b_fit import trajectory
from .b_joint import TIPS, BASIS, GRIP
from .geometry import assembly
from .b_retarget import M, palm, solve, fk, named, CHANNELS, gestures, optimize, operator_feature, PAIRS


def labels(points,half):
    rho=np.linalg.norm(points[:,[0,2]],axis=1)-.04
    axial=abs(points[:,1])-half
    return np.hypot(np.maximum(rho,0),np.maximum(axial,0))<=.006


def counts(target,actual):
    return dict(reference=int(target.sum()),false_touch=int((~target&actual).sum()),
                missed=int((target&~actual).sum()),tested=target.size)


def mount(out):
    rng=np.random.default_rng(733)
    rows=[]
    for base,mech,(split,x,a) in product(configurations(),MECH,[('primary',.003,-.04),('held',-.0028,.057)]):
        m=replace(nominal(base,mech),shift=x,tilt=a)
        fix=register(*landmarks(m,mech,pose(0.),rng,.00004))
        amended=replace(m,shift=x+fix.shift_m,tilt=a+fix.pitch_rad,mount=(0.,-.007,.020))
        for action,back in product(('pinch','cylinder','turn','withdraw'),(False,True)):
            for tag,profile in [('original',m),('registered',amended)]:
                seq=[]
                for k in range(65):
                    q,ret,angle=trajectory(action,k/64,back)
                    h,c,_=assembly(profile,q,mech,ret)
                    # Fix the same cylinder and human reference on both paired runs.
                    human=(h[TIPS]-GRIP*base.scale)@BASIS.T
                    estimated=(c[TIPS]-GRIP*base.scale)@BASIS.T
                    geom=cell(profile,mech,q,ret,angle)
                    seq.append(dict(frame=k,**counts(labels(human,.06875),labels(estimated,.06875)),
                        peak_mm=float(1000*np.linalg.norm(human-estimated,axis=1).max()),
                        gap_mm=min(geom[key] for key in KEYS),part=min(KEYS,key=geom.get),
                        strap_mm=geom['strap_mm'],bend_rad=geom['bend_rad'] or 0.))
                worst=min(seq,key=lambda r:r['gap_mm'])
                rows.append(dict(split=split,side=base.side,size=base.size,mechanism=mech,action=action,
                    backlash=back,condition=tag,registration_ok=fix.in_range,
                    residual_mm=profile.shift*1000,residual_rad=profile.tilt,
                    **{key:sum(r[key] for r in seq) for key in ('tested','reference','false_touch','missed')},
                    first=next((r['frame'] for r in seq if r['gap_mm']<0),None),
                    clash=int(worst['gap_mm']<0),worst=worst['frame'],part=worst['part'],gap_mm=worst['gap_mm'],
                    **{key:max(r[key] for r in seq) for key in ('peak_mm','strap_mm','bend_rad')}))
            require(rows[-1]['reference']==rows[-2]['reference'],'different_reference')
    table(out/'mount.csv',rows)
    groups=[]
    for split,tag in product(('primary','held'),('original','registered')):
        g=[r for r in rows if r['split']==split and r['condition']==tag]
        require(len(g)==144,'denominator')
        groups.append(dict(split=split,condition=tag,paths=len(g),
            **{key:sum(r[key] for r in g) for key in ('clash','false_touch','missed','tested','reference')},
            gap_mm=min(r['gap_mm'] for r in g),strap_mm=max(r['strap_mm'] for r in g),
            rejected=sum(not r['registration_ok'] for r in g),peak_mm=max(r['peak_mm'] for r in g)))
    table(out/'mount_groups.csv',groups)


def contact(out,grid=False):
    rows=[]
    g=dict(gestures())
    methods=('optimized','pads','pads64') if grid else ('optimized','pads')
    for gesture,method in product(('cylinder','pinch'),methods):
        prior=np.zeros(13)
        for k in range(21):
            b=1-abs(10-k)/10
            q=tuple((1-b)*np.array(g['open'])+b*np.array(g[gesture]))
            target=palm(q)
            initial=named(CHANNELS,q)
            start=time.perf_counter()
            if method=='optimized':
                x=optimize(operator_feature(M,q),prior,initial)
                status=None
            else:
                x,_,status=solve(prior if k else initial,prior,target,4,budget=64 if method=='pads64' else 16)
            elapsed=1000*(time.perf_counter()-start)
            prior=x
            p=fk(x)[0][:,:3]
            gap=1000*min(np.linalg.norm(p[i]-p[j]) for i,j in PAIRS)-10
            places=product(range(-40,121,40),range(80,241,40)) if grid else [(40,145)]
            for cx,cz in places:
                def touch(x):return labels(x-[cx*.001,0,cz*.001],.09)
                ref,actual=touch(target[0]),touch(p)
                rows.append(dict(gesture=gesture,method=method,frame=k,x_mm=cx,z_mm=cz,**counts(ref,actual),
                    target=ref.tolist(),actual=actual.tolist(),nonconverged=None if status is None else int(status<=0),
                    penetrated=int(gap<0),gap_mm=gap,elapsed_ms=elapsed))
    require(len(rows)==(3150 if grid else 84),'denominator')
    table(out/'palm.csv',rows)


def economy(out,observe=False):
    from .b_assist import trial_input, metrics, run
    rows=[];pairs=[]
    for split in (('primary','held','edge') if observe else ('primary','held')):
        held=split=='held'
        kinds=('soft',) if held else ('cup','block','cylinder')
        strengths=(.35,.55,1.)
        if split=='edge':
            strengths=(.28,.45,.50,.65,.8)
            kinds=('cup',)
        for kind,strength in product(kinds,strengths):
            start=2231 if held else 1721
            if observe:start={'primary':3101,'held':4211,'edge':6051}[split]
            for seed in range(start,start+10):
                frames=tuple(trial_input(kind,strength,seed,held))
                key=f'{split}-{kind}-{strength}-{seed}'
                batch=[]
                for policy in ('none','need_time','need_observed' if observe else 'need_economy'):
                    data=run(frames,'R',policy,strength,kind,seed=seed,grip='opposed')
                    entry=metrics(data,split,key,'S' if held else 'M')
                    rows.append(entry);batch.append(entry)
                    if entry['failure'] and policy!='none':
                        save(out/(key+'-'+policy+'.json'),dict(input=freeze(frames),trial=data))
                nop,a,b=batch
                require(nop['hash']==a['hash']==b['hash'],'different_input')
                both=a['complete'] and b['complete']
                pairs.append(dict(group=split,kind=kind,strength=strength,seed=seed,
                    lost=int(a['complete'] and not b['complete']),gain=int(b['complete'] and not a['complete']),
                    aid_ms=b['assist_ms']-a['assist_ms'],interventions=b['interventions']-a['interventions'],
                    oppose=b['opposes']-a['opposes'],opening=b['opposes_open']-a['opposes_open'],
                    slip_mm=b['slip_mm']-a['slip_mm'],lost_support=int(b['lost_support'])-int(a['lost_support']),
                    both=both,delta_ms=b['done_ms']-a['done_ms'] if both else None))
    require(len(rows)==3*len(pairs) and len(pairs)==(170 if observe else 120),'denominator')
    table(out/'trials.csv',rows)
    table(out/'paired.csv',pairs)


def main(task,out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    save(out/'study.json',dict(protocol='518eb5fb',task=task,reference='synthetic only'))
    {'palm':contact,'mount':mount,'grid':lambda p:contact(p,True),'economy':economy,'observed':lambda p:economy(p,True)}[task](out)


if __name__=='__main__':
    main(sys.argv[1],Path(sys.argv[2]))
