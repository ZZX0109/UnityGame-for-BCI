"""B0/1. Independent signed probes of desk-proxy/1, measured before fitting a candidate."""
import argparse
import csv
from dataclasses import replace
import json
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation
from .common import ROOT, CHANNELS, DIGITS, table, save, require
from .experiment import script, run


def probe():
    original=tuple(script(seed=17))
    assert len(original)==220
    rows=[]
    for mode in 'RT':
        def model(seq):
            trace=run(seq,mode,'need_slew',.55,seed=17)['frames']
            require(len(trace)==550,'duration')
            return [f['model'] for f in trace]
        ref=model(original)
        for i,key in enumerate((*CHANNELS,'rotation','position')):
            def perturb(f):
                if not 650<=f.ms<=1350:
                    return f
                if key=='rotation':
                    return replace(f,rotation=tuple(Rotation.from_rotvec([.15,0,0]).as_quat()))
                if key=='position':
                    return replace(f,wrist=(f.wrist[0]+.003,*f.wrist[1:]))
                c=list(f.controls)
                c[i]=min(1.,c[i]+.15)
                return replace(f,controls=tuple(c))
            trial=tuple(map(perturb,original))
            diff=np.abs(np.asarray(model(trial))-ref).max(axis=1)
            rows.append(dict(mode=mode,key=key,samples=len(trial),ticks=len(diff),
                        received=trial!=original,changed=bool(diff.max()),peak=float(diff.max()),
                        first_ms=int(np.argmax(diff))*10 if diff.any() else None))
    return rows


def check(source,out):
    require(not out.resolve().is_relative_to(ROOT),'local_evidence')
    out.mkdir()
    rows=probe()
    table(out/'original_probe.csv',rows)
    def data(file):
        with (source/file).open(encoding='utf-8-sig') as f:
            return list(csv.DictReader(f))
    records=[]
    for r in data('teleop/retarget.csv'):
        for i,err in enumerate(json.loads(r['tip_mm'])):
            records.append(dict(gesture=r['gesture'],method=r['method'],digit=DIGITS[i],
                           reference=i==0,relative_mm=err,angle_rad=json.loads(r['direction_rad'])[i]))
    table(out/'original_rh5.csv',records)
    angles=[r for r in records if r['method']=='optimized']
    envelope=data('envelope/envelopes.csv')
    conditions=data('envelope/challenge.csv')
    totals=dict(responses={m:[r['key'] for r in rows if r['mode']==m and r['changed']] for m in 'RT'},
                relative5=float(np.mean([r['relative_mm'] for r in angles])),
                relative4=float(np.mean([r['relative_mm'] for r in angles if not r['reference']])),
                worst=max(angles,key=lambda r:r['relative_mm']),
                sweeps=[sum(r['clash']=='True' for r in envelope if r['articulated']==flag) for flag in ['False','True']],
                mixed=[sum(r['clash']=='True' for r in conditions if r['mounting']==v) for v in ['nominal','shift','inclined']])
    save(out/'summary.json',totals)
    for m in 'RT':
        require(totals['responses'][m]==[*CHANNELS[::4],'position'],'old_sensitivity')
    require(len(angles)==65 and abs(totals['relative5']-15.43)<.01 and
            abs(totals['relative4']-19.29)<.01 and abs(totals['worst']['relative_mm']-53.76)<.01,'old_rh5')
    require(len(envelope)==1476 and len(conditions)==540 and
            totals['sweeps']==[568,22] and totals['mixed']==[0,109,10],'old_envelope')
    print(totals)


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('source',type=Path)
    parser.add_argument('out',type=Path)
    args=parser.parse_args()
    check(args.source,args.out)
