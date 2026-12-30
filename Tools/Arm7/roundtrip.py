"""Audit independent Unity recordings without altering the archived source files."""
import argparse
import csv
import hashlib
import json
import sys
from copy import deepcopy
from pathlib import Path
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'BiomechanicsLab'))
from arm_lab import evaluate
from validated_return import attach
from arm_chain import Profile

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def load(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))

def lines(path):
    return [json.loads(s) for s in path.read_text(encoding='utf-8-sig').splitlines()]

def save(path, rows):
    with path.open('w',encoding='utf-8',newline='') as out:
        w=csv.writer(out)
        w.writerows(rows)

def verify(root):
    align=[['case','revision','elbow_mm','wrist_mm']]
    summary={}
    states=[['case','frame','recomputed','otherSide']]
    for key in ('left','zero','right'):
        folder=root/'Dynamics'/('sync-'+key)
        raw=folder/'motion.ndjson'
        trial=folder/'aligned.json'
        motion=lines(raw)
        doc=load(trial)
        result=load(root/'Reimport'/key/'results.json')
        stamp=lines(root/'Back'/('l1-'+key+'.ndjson'))
        assert result['motion_sha256']==doc['motion_sha256']==digest(raw)
        assert result['trial_sha256']==digest(trial)
        assert len(stamp)==len(motion)==len(doc['frames'])==len(result['rows'])==201
        for m,b,f,g in zip(motion,doc['frames'],result['rows'],stamp):
            assert m['timestampS']==b['t_s']==f['t_s']==g['t_s']
            assert m['side']==doc['side']==result['side']==g['side']
            assert m['revision']==b['revision']==g['index']+1 and b['epoch']==m['epoch']
            def pt(s):
                p=m['kinematic'+s+'PositionBodyM']
                return np.array([p[x] for x in 'zyx'])
            e=[1000*np.linalg.norm(pt(s)-pt('Shoulder')-f['joints_m'][i]) for i,s in enumerate(['Elbow','Wrist'],1)]
            assert max(e)<=1
            align.append([key,m['revision'],*e])
        summary[key]=dict(motion=digest(raw),trial=digest(trial),input=(folder/'source.txt').read_text().splitlines()[0],
                          result=digest(root/'Reimport'/key/'results.json'),side=doc['side'],frames=len(stamp))
        states.extend([[key,*row] for row in list(csv.reader((root/'Dynamics'/('state-'+key+'.csv')).open()))[1:]])
    save(root/'alignment.csv',align)
    save(root/'state-check.csv',states)
    (root/'roundtrip.json').write_text(json.dumps(summary,indent=2))
    mutations={
        'time':{'duplicate':{'revision':1},'gap':{'timestampS':.121},'stale':{'inputFrameStatus':2},
                'epoch':{'epoch':2},'source':{'sourceId':'other'},'mixed':{'side':1},'retrograde':{'timestampS':0},
                'assist':{'hasAssistance':True},'missing':{},'digest':{},'empty':{}},
        'pose':{'prediction':{'hasWristPosePrediction':True},'noPose':{'hasPose':False},'trunk':{'trunkMode':1},
                'invalid':{'isValid':False},'degrees':{'angleUnit':'deg'},'shoulder':{},'wrongAxis':{},
                'clavicle':{},'nan':{},'absentRate':{},'oldSchema':{'schemaVersion':4}},
        'load':{'absent':{},'unknown':{},'nan':{},'duplicated_q':{},'revisionMismatch':{},'noSupport':{},
                'shared':{},'unknownTip':{},'secondHand':{'sharedLoad':True},'table':{}}
    }
    test=root/'Rejected'
    test.mkdir(exist_ok=True)
    for group,edits in mutations.items():
        rows=[['mutation','decision','reason']]
        for name,patch in edits.items():
            sample=deepcopy(doc)
            data=deepcopy(motion)
            frame=data[1]
            frame.update(patch)
            if name in ['gap','retrograde']:sample['frames'][1]['t_s']=patch['timestampS']
            if name=='missing':data.pop(2)
            if name=='empty':data.clear()
            if name=='shoulder':frame['kinematicShoulderPositionBodyM']['x']+=.0011
            if name=='wrongAxis':frame['kinematicElbowPositionBodyM']['x']*=-1
            if name=='clavicle':frame['jointVelocityRadS']['clavicleElevationRad']=.01
            if name=='absentRate':del frame['jointAccelerationRadS2']
            if name=='absent':del sample['payload_kg']
            if name=='unknown':sample['payload_kg']=None
            if name=='nan':
                if group=='pose':frame['jointVelocityRadS']['elbowFlexionRad']=float('nan')
                else:sample['frames'][0]['support_n']=float('nan')
            if name=='duplicated_q':sample['frames'][0]['q_rad']=[0]*7
            if name=='revisionMismatch':sample['frames'][1]['revision']=0
            if name=='noSupport':del sample['frames'][0]['support_n']
            if name=='shared':sample['shared_by_hands']=True
            if name=='unknownTip':sample['tip_frame']='unknown'
            if name=='table':sample['frames'][0]['table_reaction_n']=6.
            tmp=test/'mutation.ndjson'
            tmp.write_text('\n'.join(map(json.dumps,data)))
            sample['motion_sha256']=digest(tmp) if name!='digest' else '0'*64
            try:
                attach(sample,tmp,Profile())
                evaluate(sample,Profile())
            except (ValueError,TypeError,KeyError) as exc:
                rows.append([name,'pose only',str(exc)])
            else:
                raise AssertionError(name)
        save(root/('reject-'+group+'.csv'),rows)
    assert digest(raw)==doc['motion_sha256']
    print('603 joined, maximum errors mm',np.max(np.array(align[1:])[:,2:].astype(float),axis=0))

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('root',type=Path)
    verify(parser.parse_args().root)
