"""B2/B7. Parameter screen after independent mounting registration (O05–07, O15–17)."""
from dataclasses import replace
from itertools import product
from pathlib import Path
import sys
import numpy as np
from .b_fit import GRID, POSES, MECH, configurations, cell, nominal
from .common import ROOT, table, save, require, pose
from .guide_fit import register, landmarks

HEIGHTS=(.012,.014,.016,.018,.020)
HELD=((-.002,.05),(-.0036,-.053))
KEYS=('clearance_mm','web_gap_mm','palm_gap_mm','cuff_rest_mm')


def study(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    save(out/'plan.json',dict(action='register then change height',mm=[1000*h for h in HEIGHTS],
        primary='all checked gaps nonnegative on both partitions, no new joint errors',
        exclusion='strap and pressure limits are unknown; never promote to hardware',
        held=HELD,noise_m=.00004,seed=457))
    rng=np.random.default_rng(457)
    rows=[]
    for base,mech,(x,t) in product(configurations(),MECH,(*GRID,*HELD)):
        profile=replace(nominal(base,mech),shift=x,tilt=t)
        setting=register(*landmarks(profile,mech,pose(0.),rng,.00004))
        for gesture,q in POSES.items():
            original=cell(profile,mech,q)
            for z in HEIGHTS:
                trial=replace(profile,mount=(0.,0.,z),shift=x+setting.shift_m,tilt=t+setting.pitch_rad)
                response=cell(trial,mech,q)
                before=min(original[k] for k in KEYS)
                after=min(response[k] for k in KEYS)
                rows.append(dict(side=base.side,size=base.size,mechanism=mech,shift_mm=1000*x,
                    rad=t,partition='held' if (x,t) in HELD else 'grid',pose=gesture,height_mm=round(1000*z),
                    registered=setting.in_range,fit_mm=setting.peak_fit_mm,adjust_mm=setting.shift_m*1000,
                    adjust_rad=setting.pitch_rad,prior_core=original['clash'],core=response['clash'],
                    before_mm=before,after_mm=after,worst_part=min(KEYS,key=response.get),
                    recovered=bool(before<0<=after),regressed=bool(after<0<=before),
                    axis_mm=response['axis_mm'],index_tip_mm=response['index_tip_mm'],
                    strap_mm=response['strap_mm'],contact_surface_observed=False))
    table(out/'variants.csv',rows)
    results=[]
    for mech,z,split in product(MECH,HEIGHTS,('grid','held')):
        group=[r for r in rows if r['mechanism']==mech and r['partition']==split and r['height_mm']==round(1000*z)]
        results.append(dict(mech=mech,guide_mm=round(1000*z),split=split,n=len(group),
            original=sum(r['prior_core'] for r in group),core=sum(r['core'] for r in group),
            combined=sum(r['after_mm']<0 for r in group),rejected=sum(not r['registered'] for r in group),
            prior_combined=sum(r['before_mm']<0 for r in group),
            recovered=sum(r['recovered'] for r in group),regressed=sum(r['regressed'] for r in group),
            minimum_mm=min(r['after_mm'] for r in group),peak_axis_mm=max(r['axis_mm'] for r in group),
            peak_strap_mm=max(r['strap_mm'] for r in group)))
    table(out/'summary.csv',results)
    require(len(rows)==12870,'denominator')
    print('complete',len(rows),'fully clear groups',sum(r['combined']==r['rejected']==0 for r in results))


def plate(out,final=False):
    """Follow-up only. No replacement of the frozen height-only grid."""
    from .geometry import drawings
    from .envelope import articulated
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    settings=((-6,18),(-6.5,19),(-7,20)) if final else ((-8,20),(-8,22))
    held=((-.00235,.054),(.00345,-.047)) if final else ((.00265,.056),(-.00335,-.026))
    seed=6342 if final else 1847
    save(out/'plan.json',dict(fixed_before_followup=settings,coordinates='local y then dorsal z mm',
        test='13 static and 41 continuous samples, both directions',
        holdout=held,seed=seed,criterion='nonnegative modeled gaps on grid and held, inspect 22 mm strap warning separately',
        unknown='physical strap tolerance, contact pressure, comfort and armrest geometry'))
    cases=[('static',key,q,False) for key,q in POSES.items()]+[
        ('cycle',str(k),pose(1-abs(20-k)/20),k>20) for k in range(41)]
    rng=np.random.default_rng(seed)
    rows=[]
    for base,mech,(x,t) in product(configurations(),MECH,(*GRID,*held)):
        profile=replace(nominal(base,mech),shift=x,tilt=t)
        setting=register(*landmarks(profile,mech,pose(0.),rng,.00004))
        for y,z in settings:
            trial=replace(profile,mount=(0.,y*.001,z*.001),shift=x+setting.shift_m,tilt=t+setting.pitch_rad)
            if x==t==0:
                drawings(out,replace(trial,shift=0.,tilt=0.),mech,articulated,'-plate'+str(z),skin_radius_mm=6)
            for group,key,q,back in cases:
                r=cell(trial,mech,q,back)
                rows.append(dict(split='held' if (x,t) in held else 'grid',group=group,key=key,
                    original_shift_mm=x*1000,original_tilt_rad=t,plate_y_mm=y,height=z,
                    registered=setting.in_range,worst_part=min(KEYS,key=r.get),
                    gap_mm=min(r[n] for n in KEYS),**r))
    table(out/'variants.csv',rows)
    groups=[]
    for z,mech,split,group in product([z for y,z in settings],MECH,('grid','held'),('static','cycle')):
        entries=[r for r in rows if (r['height'],r['mechanism'],r['split'],r['group'])==(z,mech,split,group)]
        worst=min(entries,key=lambda r:r['gap_mm'])
        groups.append(dict(height_mm=z,mechanism=mech,split=split,group=group,n=len(entries),
            clash=sum(r['gap_mm']<0 for r in entries),reject=sum(not r['registered'] for r in entries),
            min_mm=worst['gap_mm'],part=worst['worst_part'],side=worst['side'],size=worst['size'],
            example=worst['key'],max_strap_mm=max(r['strap_mm'] for r in entries)))
    table(out/'summary.csv',groups)
    require(len(rows)==10692*len(settings),'denominator')
    print(len(rows),sum(g['clash'] for g in groups),sum(g['reject'] for g in groups))


if __name__=='__main__':
    if '--compact' in sys.argv[2:]:plate(Path(sys.argv[1]),True)
    elif '--plate' in sys.argv[2:]:plate(Path(sys.argv[1]))
    else:study(Path(sys.argv[1]))
