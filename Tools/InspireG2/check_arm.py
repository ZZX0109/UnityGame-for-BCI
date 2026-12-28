"""Rebuild the seven-axis transforms from the original XML, independent of Unity.
python check_arm.py tiangong3_inspire.urdf Results/InspireG2 > arm-audit.json
Requires Python 3.10+, numpy and scipy. No device APIs.
"""
from pathlib import Path
import argparse
import hashlib
import json
from xml.etree import ElementTree
import numpy as np
from scipy.spatial.transform import Rotation
from verify_record import inspect, require

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
BASE = np.array([-.48, .35, .28])
CENTER = np.array([.102240117, -.003236759, .163953307])


def load(file):
    xml = file.read_bytes().replace(b'\r\n', b'\n')
    require(hashlib.sha256(xml).hexdigest() == '42689a4899a5c79bac1840b841f630d3e955dcfc2cc0102068910915cd7e4112', 'URDF')
    parent = {j.find('child').get('link'): j for j in ElementTree.fromstring(xml).findall('joint')}
    link = 'right_hand_palm'
    joints = []
    while link != 'waist_pitch_link':
        j = parent[link]
        o = j.find('origin')
        p = np.fromstring(o.get('xyz'), sep=' ')
        rot = Rotation.from_euler('xyz', np.fromstring(o.get('rpy'), sep=' ')).as_matrix()
        axis, limits = None, None
        if j.get('type') == 'revolute':
            axis = np.fromstring(j.find('axis').get('xyz'), sep=' ')
            limits = [float(j.find('limit').get(k)) for k in ('lower','upper','velocity')]
        joints.insert(0, (p,rot,axis,limits))
        link = j.find('parent').get('link')
    require(len(joints)==9, 'chain length')
    return joints


def fk(joints, q):
    n = len(q)
    p = np.tile(BASE, (n,1))
    r = np.tile(np.eye(3), (n,1,1))
    for i,(pos,rot,axis,limits) in enumerate(joints):
        p += r @ pos
        r = r @ rot
        if axis is not None:
            require(np.all((q[:,i] >= limits[0]-2e-7) & (q[:,i] <= limits[1]+2e-7)), 'limit')
            r = r @ Rotation.from_rotvec(q[:,i,None]*axis).as_matrix()
    return p,r


def summary(x):
    return dict(p95=float(np.percentile(x,95)), peak=float(np.max(x)))


def trajectories(joints, folder):
    inp = np.loadtxt(HERE/'arm-targets.csv', delimiter=',',skiprows=1)
    data = np.loadtxt(folder/'arm705.csv', delimiter=',',skiprows=1)
    require(data.shape==(705,29) and np.isfinite(data).all() and np.array_equal(inp[:,0],data[:,0]), 'samples')
    target = Rotation.from_quat(inp[:,5:]).as_matrix()
    out = {}
    for name,col in [('geometric',6),('rate_limited',13),('manual_smoothing',22)]:
        q = data[:,col:col+7]
        pos,r = fk(joints,q)
        dp = pos + r@CENTER - inp[:,2:5]
        mm = np.linalg.norm(dp,axis=1)*1000
        angle = Rotation.from_matrix(r@target.transpose(0,2,1)).magnitude()*180/np.pi
        speed = 40*np.diff(q,axis=0)
        peak = np.max(np.abs(speed))
        acceleration = np.max(np.abs(40*np.diff(speed,axis=0)))
        require(peak<=2.8001 and acceleration<32.001, 'speed/acceleration')
        if name!='manual_smoothing':
            require(np.max(mm)<.5 and np.max(angle)<.5, 'kinematic residual')
        # Least-squares time displacement of the centre along the reference tangent.
        tangent = np.gradient(inp[:,2:5],.025,axis=0)
        lag = -1000*np.sum(dp*tangent)/np.sum(tangent*tangent)
        out[name] = dict(mm=summary(mm), degrees=summary(angle), peak_rad_s=float(peak),
                         peak_rad_s2=float(acceleration), centre_lag_ms=float(lag))
    return out


def read(file):
    return [json.loads(line) for line in file.read_text(encoding='utf-8-sig').splitlines()]


def points(v):
    return np.array([[p[k] for k in 'xyz'] for p in v])


def audit(joints, folder):
    model = ROOT/'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json'
    out = dict(samples=705, tracking=trajectories(joints, folder), trials={})
    for path in sorted(folder.glob('arm-*.jsonl')):
        info = inspect(path, model)
        rows = read(path)
        solids = [row['solid'] for row in rows]
        states = [s['arm'] for s in solids]
        q = np.array([a['actual'] for a in states])
        pos,r = fk(joints,q)
        root = points(s['wrist'] for s in solids)
        wrist = Rotation.from_quat([[s['wristQ'][k] for k in 'xyzw'] for s in solids])
        delta = np.linalg.norm(pos-root,axis=1)
        angle = (Rotation.from_matrix(r)*wrist.inv()).magnitude()
        require(delta.max()<2e-6 and angle.max()<2e-5, 'wrist != FK')
        item = points(s['item']['p'] for s in solids)
        mask = np.array([s['padMask'] for s in solids])
        grounded = np.array([s['ground'] for s in solids])
        target = item[0]+np.array([.036,.089,0])
        result = dict(n=len(rows), sha256=info['sha256'], max_root_mm=float(delta.max()*1000),
                      max_root_deg=float(np.degrees(angle.max())), air_five=int(((mask==31)&~grounded).sum()),
                      lift_mm=float(1000*(item[:,2].max()-item[0,2])),
                      xy_mm=float(1000*np.linalg.norm(item[-1,:2]-item[0,:2])),
                      landing_error_mm=float(1000*np.linalg.norm(item[-1]-target)),
                      stops=sorted(set(a['stop'] for a in states if a['stop'])),
                      penetration_mm=info['peak_penetration_mm'])
        if path.stem.startswith('arm-success'):
            first = next(i for i,rw in enumerate(rows) if rw['setup']['request']=='lift')
            require(first>=12 and np.all(mask[first-12:first]==31), 'early lift')
            require(np.all(grounded[-20:]) and not any(s['mask'] for s in solids[-20:]), 'release')
            require(result['landing_error_mm']<10 and result['lift_mm']>80 and
                    result['xy_mm']>90 and not result['stops'], 'payload transfer')
            require(all(len(row['feedback']['q'])==13 for row in rows), 'hand channels')
        if path.stem=='arm-locked':
            require(np.ptp(q,axis=0).max()==0 and states[-1]['positionError']>.06, 'lock')
        if path.stem=='arm-zero-friction':
            require(result['lift_mm']<8, 'zero friction')
        if path.stem=='arm-gap':
            require(any(s['stop']=='input gap' for s in states) and item[-1,2]<.03, 'loss')
        out['trials'][path.stem]=result
    for name in ('success0','success1','success2','locked','blocked','gap','zero-friction'):
        require('arm-'+name in out['trials'],'missing '+name)
    return out


if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('urdf',type=Path)
    p.add_argument('folder',type=Path)
    a = p.parse_args()
    print(json.dumps(audit(load(a.urdf),a.folder), indent=2, allow_nan=False))
