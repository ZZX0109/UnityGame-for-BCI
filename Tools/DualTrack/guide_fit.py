"""R01–R03/T01. Synthetic fitting study. References O05–07 and O15–17.
All inputs are in SI units. No tracker, skin force or clinical fit is inferred.
"""
import dataclasses as dc
import math
from collections import defaultdict

import numpy as np

from .common import digest, pose, require, save, table
from .envelope import A, ROOTS, articulated, inspect
from .geometry import assembly, configurations, drawings, gestures, segment_gap


# Model hypotheses, not acceptance thresholds or measured device specifications.
PITCH_STEP = math.radians(.5)
LATERAL_STEP = .00025
PITCH_RANGE = 7 * PITCH_STEP
LATERAL_RANGE = .004
SITES = [0, 1, *ROOTS]
VARIANTS = ('stock', 'cable16', 'registered', 'spacer16')
MOUNTS = (('nominal',0.,0.),('shift',.003,-.04),('inclined',-.002,.05),
          ('held-out',-.0036,-.053))
MECHANISMS = ('link','tendon','capture')


@dc.dataclass(frozen=True)
class Setting:
    shift_m: float
    pitch_rad: float
    peak_fit_mm: float
    in_range: bool


def register(reference, measured):
    """Estimate only the two adjustable coordinates from corresponding markers."""
    a,b = (np.asarray(x,dtype=float) for x in (reference,measured))
    require(a.shape==b.shape==(len(SITES),3) and np.isfinite(a).all()
            and np.isfinite(b).all(), 'missing_marker')
    # A reversed fixture must not be compensated as a lateral translation.
    require((a[2,0]-a[-1,0])*(b[2,0]-b[-1,0])>0, 'side_or_degenerate')
    u,v = a[:,1:]-a[0,1:], b[:,1:]-b[0,1:]
    cross = np.sum(u[:,0]*v[:,1] - u[:,1]*v[:,0])
    dot = np.sum(u*v)
    require(math.hypot(cross,dot)>1e-12, 'degenerate')
    pitch = math.atan2(cross,dot)
    lateral = float(np.median(b[:,0]-a[:,0]))
    sn,cs = math.sin(pitch),math.cos(pitch)
    predicted = a @ np.array([[1,0,0],[0,cs,sn],[0,-sn,cs]]) + [lateral,0.,0.]
    peak = float(np.linalg.norm(predicted-b,axis=1).max())
    # Inconsistent landmarks are retained as rejected cases in the control study.
    allowed = (abs(pitch)<=PITCH_RANGE and abs(lateral)<=LATERAL_RANGE
               and peak<=LATERAL_STEP)
    return Setting(-round(lateral/LATERAL_STEP)*LATERAL_STEP if allowed else 0.,
                   -round(pitch/PITCH_STEP)*PITCH_STEP if allowed else 0., peak*1000, allowed)


def landmarks(profile, mechanism, controls, rng, noise_m):
    human,device,_ = assembly(profile,controls,mechanism)
    noise = rng.uniform(-noise_m,noise_m,(len(SITES),3))
    return human[SITES], device[SITES]+noise


def adjust(profile, setting, mechanism, variant):
    require(variant in VARIANTS and mechanism in MECHANISMS, 'variant')
    cable = mechanism=='tendon' and variant!='stock'
    spacer = .016 if cable or variant=='spacer16' else profile.mount[2]
    active = variant=='registered' and setting.in_range
    return dc.replace(profile, mount=(*profile.mount[:2],spacer),
                      tilt=profile.tilt+(setting.pitch_rad if active else 0.),
                      shift=profile.shift+(setting.shift_m if active else 0.))


def witness(profile, q, mechanism, returning, row):
    # Check the worst pair by a scalar segment calculation independent of
    # the vectorized distance sweep. Dimensions match the original capsules.
    h,_,d = articulated(profile,q,mechanism,returning)
    radius = .001 if mechanism=='tendon' else .002
    i,j = (index-1 for index in row['joints'])
    human = segment_gap(d[i],d[i+1],h[j],h[j+1]) - radius - .006
    other = min(segment_gap(d[i],d[i+1],d[j],d[j+1]) for i in A for j in A
                if i<j and (i-2)//5!=(j-2)//5) - radius*2
    release = min(segment_gap(d[0],d[0]+[0.,0.,.025],h[i],h[i+1]) for i in A) - .011
    require(abs(1000*min(human,other,release)-row['clearance_mm'])<1e-6,'witness')


def fixtures():
    sweep = [('sweep',str(i),pose(1-abs(20-i)/20),i>20) for i in range(41)]
    hold = [('gesture',name,q,False) for name,q in list(gestures())[3:]]
    return sweep+hold

def study(out, revision):
    out.mkdir()
    data = fixtures()
    open_pose = next(gestures())[1]
    assumptions = dict(schema='guide-fit/1',revision=revision,source='synthetic',
        sources=['O05','O06','O07','O15','O16','O17'],marker_ids=[x+1 for x in SITES],
        pitch_step_rad=PITCH_STEP,pitch_range_rad=PITCH_RANGE,lateral_step_m=LATERAL_STEP,
        lateral_range_m=LATERAL_RANGE,marker_fit_residual_limit_m=LATERAL_STEP,
        mount_inputs=MOUNTS,variants=VARIANTS,seed=187,marker_noise_held_out_m=.00005,
        q_hash=digest(data),contact_threshold_m=0.,human_radius_m=.006,
        guide_radius_m={'link':.002,'tendon':.001,'capture':.002})
    save(out/'input.json',dict(assumptions=assumptions,frames=data))
    rng = np.random.default_rng(187)
    rows,controls,summary = [],[],[]
    for m in configurations():
        for mech in MECHANISMS:
            for label,shift,pitch in MOUNTS:
                device = dc.replace(m,shift=shift,tilt=pitch)
                reference,obs = landmarks(device,mech,open_pose,rng,.00005 if label=='held-out' else 0.)
                setting = register(reference,obs)
                key = dict(side=m.side,size=m.size,mechanism=mech,mounting=label)
                controls.append(dict(**key,**dc.asdict(setting),reference_m=reference.tolist(),
                                     observed_m=obs.tolist()))
                for variant in VARIANTS:
                    fitted = adjust(device,setting,mech,variant)
                    if label=='held-out' and variant=='registered':
                        drawings(out,fitted,mech,articulated,'-fitted',skin_radius_mm=6)
                    base = dict(**key,variant=variant,guide_mm=fitted.mount[2]*1000,
                                accepted=variant!='registered' or setting.in_range)
                    worst = {}
                    for group,name,q,back in data:
                        row = dict(**base,group=group,frame=name,
                                   **inspect(fitted,q,mech,back,True))
                        rows.append(row)
                        if group not in worst or row['clearance_mm'] < worst[group][0]['clearance_mm']:
                            worst[group] = row,q,back
                    for row,q,back in worst.values():
                        witness(fitted,q,mech,back,row)
                        summary.append(row)
    groups = defaultdict(list)
    for r in rows:
        groups[(r['mounting'],r['group'],r['variant'])].append(r)
    counts = []
    for (label,group,variant),batch in groups.items():
        hits = [r for r in batch if r['clash']]
        counts.append(dict(mounting=label,group=group,variant=variant,
            total=len(batch),clash=len(hits),rejected=sum(not r['accepted'] for r in batch),
            first=[hits[0][k] for k in ('side','size','mechanism','frame')] if hits else None,
            min_mm=min(r['clearance_mm'] for r in batch),max_axis_mm=max(r['axis_mm'] for r in batch),
            max_strap_mm=max(r['strap_mm'] for r in batch)))
    for file,items in [('registration',controls),('frames',rows),('worst',summary),('counts',counts)]:
        table(out/(file+'.csv'),items)
    return dict(frames=len(rows),verified_pairs=len(summary),counts=counts)
