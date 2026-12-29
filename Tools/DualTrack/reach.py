"""DEX reach necessary condition. Uses original logged tool goals, never changes the base."""
from pathlib import Path
import json
import numpy as np
from scipy.spatial.transform import Rotation
from .common import ROOT,require,table


def load():
    return json.loads(next((ROOT/'Assets/VirtualHand/Experiments/InspireG2').rglob('ArmModel.json')).read_text())


def origin(f):
    return np.asarray(f['p']),Rotation.from_euler('xyz',f['rpy'])


def compose(a,b):
    return a[0]+a[1].apply(b[0]),a[1]*b[1]


def inverse(a):
    return -a[1].inv().apply(a[0]),a[1].inv()


def vector(obj):
    return np.array([obj[k] for k in 'xyz'])


def dex_bound(m):
    js=m['joints']
    require([j['axis'] for j in js]==[[0,1,0],[1,0,0],[0,0,1],[0,1,0],[0,0,1],[0,1,0],[1,0,0]],'axis')
    require(not np.any([j['rpy'] for j in js[1:]]),'origins')
    q=[np.array(j['p']) for j in js]
    require(not np.any(q[1][[0,2]]) and not np.any(q[2][:2]) and not np.any(q[5][:2]),'collinearity')
    # Origins 2, 4, 6 form a triangle. J3 only rotates J4 about the upper arm
    # axis. J5 only rotates the collinear displacement to J6 about that axis.
    shoulder=m['bench']+q[0]+origin(js[0])[1].apply(q[1])
    limit=np.linalg.norm(q[2]+q[3])+np.linalg.norm(q[4]+q[5])
    mount=compose(compose(origin(m['fh']),origin(m['hp'])),inverse(origin(m['sp'])))
    def gap(tool):
        at,rot=compose(tool,inverse(mount))
        # Distance shoulder -> J6 minimized over every rotation of the last axis.
        # Allowing a complete turn only makes the lower bound more conservative.
        local=rot.inv().apply(at-shoulder)
        return np.hypot(local[0]-q[6][0],np.linalg.norm(local[1:])-np.linalg.norm(q[6][1:]))-limit
    return gap


def check(folder,out):
    model=load()
    gap=dex_bound(model)
    results=[]
    for i in range(5):
        f=next(folder.rglob('arm-pair%d.jsonl'%i))
        with f.open(encoding='utf-8-sig') as data:
            for n,line in enumerate(data):
                row=json.loads(line)
                rec=row['solid']['arm']
                rot=Rotation.from_quat([rec['rotation'][k] for k in 'xyzw'])
                goal=vector(rec['goal'])
                actual=(model['bench'],Rotation.identity())
                for j,a in zip(model['joints'],rec['actual']):
                    actual=compose(compose(actual,origin(j)),(np.zeros(3),Rotation.from_rotvec(a*np.array(j['axis']))))
                actual=compose(compose(compose(actual,origin(model['fh'])),origin(model['hp'])),inverse(origin(model['sp'])))
                require(gap(actual)<1e-6,'actual outside analytic bound')
                dp=1000*np.linalg.norm(actual[0]-vector(row['solid']['wrist']))
                wrist=Rotation.from_quat([row['solid']['wristQ'][k] for k in 'xyzw'])
                dr=np.degrees((actual[1].inv()*wrist).magnitude())
                require(dp<.01 and dr<.005,'FK mismatch '+str((i,n,dp,dr)))
                results.append(dict(case=i,frame=n,delta_mm=dp,delta_deg=dr,stop=rec['stop'],gap_mm=1000*gap((goal,rot)),
                    actual_gap_mm=1000*gap(actual),direction_deg=np.degrees((rot.inv()*actual[1]).magnitude()),
                    position_mm=1000*np.linalg.norm(goal-actual[0]),clearance_mm=1000*rec['distance']))
    table(out,results)
    return [(i,max(x['gap_mm'] for x in results if x['case']==i)) for i in range(5)]
