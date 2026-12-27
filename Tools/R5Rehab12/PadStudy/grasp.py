"""Five independent simulated fingertip pads, one vertical stage and a free rigid object.
No object attachment, no kinematic repositioning after release, no hardware interface.
"""
from collections import Counter
from pathlib import Path
import argparse
import csv
import json
import random
import pybullet as p

GRASPS = {'pinch': [0.0], 'tripod': [-.010, .010], 'wrap': [-.027, -.009, .009, .027]}
ZERO = (0., 0., 0.)
ROT = (0., 0., 0., 1.)
HZ = 240


def smooth(t):
    t = min(1., max(0., t))
    return t*t*(3.-2*t)


def hand(mode):
    # Thumb at -X, opposed pads at +X. Inactive pads stay retracted.
    # Each active pad can stall independently, with a common total force budget.
    offsets = GRASPS[mode]
    opposing = offsets + [.060+.017*k for k in range(4-len(offsets))]
    pad = p.createCollisionShape(p.GEOM_BOX, halfExtents=(.006, .007, .016))
    base = p.createMultiBody(
        baseMass=0, baseCollisionShapeIndex=-1, basePosition=[0, 0, .043],
        linkMasses=[.18]+[.023]*5, linkCollisionShapeIndices=[-1]+[pad]*5,
        linkVisualShapeIndices=[-1]*6,
        linkPositions=[ZERO, (-.056, 0, 0)] + [(.056, y, 0) for y in opposing],
        linkOrientations=[ROT]*6, linkInertialFramePositions=[ZERO]*6,
        linkInertialFrameOrientations=[ROT]*6, linkParentIndices=[0]+[1]*5,
        linkJointTypes=[p.JOINT_PRISMATIC]*6,
        linkJointAxis=[(0, 0, 1), (1, 0, 0)]+[(-1, 0, 0)]*4)
    for i in range(1, 6):
        p.changeDynamics(base, i, lateralFriction=.8, spinningFriction=.0005, restitution=0)
    return base


def trial(seed, mode, condition, capture=None):
    r = random.Random(51100+seed)
    shape = 'box' if seed%2 else 'cylinder'
    width = r.uniform(.039, .078)
    mass = r.uniform(.05, .26)
    mu = r.uniform(.45, .9)
    dx = r.uniform(-.004, .004)
    dy = r.uniform(-.004, .004)
    p.resetSimulation()
    p.setGravity(0, 0, -9.81)
    p.setPhysicsEngineParameter(fixedTimeStep=1/HZ, numSolverIterations=45, deterministicOverlappingPairs=1)
    plane = p.createMultiBody(0, p.createCollisionShape(p.GEOM_PLANE))
    geom = (p.createCollisionShape(p.GEOM_BOX, halfExtents=[width/2, .041, .04])
            if shape=='box' else p.createCollisionShape(p.GEOM_CYLINDER, radius=width/2, height=.08))
    obj = p.createMultiBody(mass, geom, basePosition=(dx, dy, .0402))
    mu = {'slick':.04, 'reduced':.18}.get(condition, mu)
    p.changeDynamics(obj, -1, lateralFriction=mu, restitution=0)
    rig = hand(mode)
    if condition=='no_thumb':
        p.setCollisionFilterPair(rig, obj, 1, -1, 0)
    first = cycle(rig, obj, plane, mode, condition, 4.8, capture)
    retry = 'na'
    reasons = []
    if condition=='reduced' and first['outcome']!='placed':
        # Same resting object. Do not re-center or restore it. Exclude still-moving objects.
        for _ in range(80):
            p.stepSimulation()
        pos, rot = p.getBasePositionAndOrientation(obj)
        velocity, omega = p.getBaseVelocity(obj)
        supported = any(c[9]>.002 for c in p.getContactPoints(obj, plane))
        centered = abs(pos[0])+width/2 < .048 and abs(pos[1]) < .009
        clear = not p.getContactPoints(rig, obj)
        stationary = max(map(abs, velocity))<.01 and max(map(abs, omega))<.05
        upright = p.getMatrixFromQuaternion(rot)[8]>.99
        gates = dict(supported=supported, centered=centered, clear=clear, stationary=stationary, upright=upright)
        reasons = [name for name,ok in gates.items() if not ok]
        if not reasons:
            retry = cycle(rig, obj, plane, mode, condition, 9.6, capture)['outcome']
        else:
            retry = 'ineligible'
    return dict(seed=seed, mode=mode, condition=condition, shape=shape, width_mm=round(width*1000, 3),
                mass_g=round(mass*1000, 3), mu=round(mu, 4), **first, retry=retry, retry_blocked_by='|'.join(reasons))


def cycle(rig, obj, plane, mode, condition, load, capture):
    n = len(GRASPS[mode])
    forces = [80, load]+[load/n]*n+[2.]*(4-n)
    # Step a smooth open -> squeeze -> lift -> hold -> lower -> open cycle.
    lifted = opposed = supported = opened = stable = 0
    peak = slip = 0.
    pads_seen = set()
    for k in range(264):
        lift = .064*(smooth((k-64)/54)-smooth((k-150)/54))
        grip = .038*(smooth((k-8)/45)-smooth((k-218)/34))
        targets = [lift, 0. if condition in ('no_thumb','parked') else grip]+[grip]*n+[0.]*(4-n)
        p.setJointMotorControlArray(rig, range(6), p.POSITION_CONTROL, targetPositions=targets,
                                    forces=forces, positionGains=[.4]*6)
        p.stepSimulation()
        z = p.getBasePositionAndOrientation(obj)[0][2]-.04
        peak = max(z, peak)
        if k<118 or 150<=k<211 or 218<=k<254:
            continue
        hits = {c[3] for c in p.getContactPoints(rig, obj) if c[9]>.002}
        on_table = any(c[9]>.002 for c in p.getContactPoints(obj, plane))
        both = 1 in hits and any(2<=i<=n+1 for i in hits)
        if k<150:
            pads_seen.update(hits)
            if z>.05 and not on_table:
                lifted += 1
                stable += int(both)
            if both:
                opposed += 1
            slip = max(slip, lift-z)
        elif k<218:
            supported += int(on_table and both)
        else:
            opened += int(on_table and not hits and abs(z)<.002)
        if capture is not None:
            capture.append((k, z, len(hits), both, on_table))
    status = ('no_lift' if peak<.05 else 'unstable' if stable<30 else
              'unsupported' if not supported else 'release' if opened<8 else 'placed')
    return dict(outcome=status, peak_mm=round(peak*1000, 3), lift_frames=lifted, opposed_frames=opposed, stable_frames=stable,
                max_lag_mm=round(slip*1000, 3), contact_pads=len(pads_seen), supported_frames=supported,
                release_frames=opened)


def run(count, folder):
    folder.mkdir(exist_ok=True, parents=True)
    stats = {}
    retries = Counter()
    with (folder/'trials.csv').open('w', newline='') as out:
        writer = None
        for i in range(count):
            for mode in GRASPS:
                for condition in ['normal','reduced','slick','parked','no_thumb']:
                    row = trial(i, mode, condition)
                    if row['retry']!='na':
                        retries[row['retry']] += 1
                    if condition=='no_thumb' and row['opposed_frames']:
                        raise RuntimeError("unopposed contact")
                    if not writer:
                        writer = csv.DictWriter(out, list(row), lineterminator='\n')
                        writer.writeheader()
                    writer.writerow(row)
                    key = f"{condition}/{mode}/{row['shape']}"
                    stats.setdefault(key, Counter())[row['outcome']] += 1
            if (i+1)%16==0:
                print(i+1, 'objects', flush=True)
    summary = dict(pybullet=p.getAPIVersion(), objects=count, trials=count*15, results=stats, retries=retries)
    (folder/'results.json').write_text(json.dumps(summary, indent=2, sort_keys=True)+'\n')
    print(json.dumps(summary, indent=2))
    if any(v['placed'] for k,v in stats.items() if k.startswith('no_thumb/')):
        raise RuntimeError('unopposed grasp counted')


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('out',type=Path)
    ap.add_argument('--count',type=int,default=128)
    args = ap.parse_args()
    if not 1<=args.count<=10000:
        ap.error('object count must be in [1,10000]')
    p.connect(p.DIRECT)
    try:
        run(args.count, args.out)
    finally:
        p.disconnect()
