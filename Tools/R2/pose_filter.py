"""Development-only shadow comparison for HandMappingSession NDJSON. Never drives contact."""
import argparse
import json
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation

# Match BareHandDualArmRig.BoneSpans. No connection between adjacent fingers.
PARENT = np.array([0 if i in (1, 2, 6, 11, 16, 21) else i-1 for i in range(1, 26)])
TIPS = [5, 10, 15, 20, 25]


def frames(rows, side):
    """Yield Unity receipt times. None explicitly breaks history on loss."""
    last = None
    for r in rows:
        if r['side'] != side:
            continue
        if r['units'] != 'm' or len(r['valid']) != 26 or len(r['tracked']) != 26:
            raise ValueError('expected 26 XR joints in metres')
        if not all(v is True for v in r['valid']):
            yield None
            continue
        t, seq = r['receivedTime'], r['dynamicSequence']
        if not np.isfinite(t) or t < 0 or type(seq) is not int or seq < 0:
            raise ValueError('bad receipt')
        if last is not None:
            if (t, seq) == last:  # multiple display frames can share an input
                continue
            if t <= last[0] or seq <= last[1]:
                raise ValueError('nonmonotonic input, split sessions')
        last = t, seq
        def values(k, axes):
            a = np.array([[j[k][x] for x in axes] for j in r['tracked']], float)
            if not np.isfinite(a).all():
                raise ValueError('invalid joint')
            return a
        yield t, values('position','xyz'), Rotation.from_quat(values('rotation','xyzw'))


def offsets(p, q):
    return q[PARENT].inv().apply(p[1:] - p[PARENT])


def calibrate(open_samples):
    """Use only earlier open-hand samples in the same coordinate convention."""
    valid = [s for s in open_samples if s is not None]
    if len(valid) < 3 or valid[-1][0]-valid[0][0] < 2.9:
        raise ValueError('need three seconds of open-hand calibration')
    if np.max(np.diff([s[0] for s in valid])) >= .15:
        raise ValueError("interrupted calibration")
    bones = np.median([offsets(p, q) for _, p, q in valid], axis=0)
    if not np.isfinite(bones).all() or np.min(np.linalg.norm(bones, axis=1)) < 1e-5:
        raise ValueError('degenerate bone calibration')
    return bones


def fk(wrist, local, bones):
    origin = np.zeros((26,3))
    origin[0] = wrist
    absolute = [local[0]]
    for i, parent in enumerate(PARENT):
        origin[i+1] = origin[parent] + absolute[parent].apply(bones[i])
        absolute.append(absolute[parent] * local[i+1])
    return origin, Rotation.concatenate(absolute)


def alpha(dt, hz):
    return 1 - 1/(1 + 2*np.pi*dt*hz)


def local_rotations(q):
    return Rotation.concatenate([q[0], q[PARENT].inv()*q[1:]])


def filtered(samples, bones, cutoff, gain):
    """1 Hz derivative. Speed uses m/s for wrist and rad/s for local rotations."""
    if not (0 < cutoff < np.inf and 0 <= gain < np.inf):
        raise ValueError('invalid bandwidth')
    last = None
    for sample in samples:
        if sample is None:
            last = None
            yield None
            continue
        t, p, q = sample
        rel = local_rotations(q)
        if last is None or t-last >= .150:
            v = np.zeros((27,3))
            wrist, local = p[0].copy(), rel
        else:
            dt = t-last
            if not dt > 0:
                raise ValueError('clock')
            raw = np.vstack((p[0]-prev, (prev_q.inv()*rel).as_rotvec())) / dt
            v += alpha(dt,1)*(raw-v)
            a = alpha(dt, cutoff + gain*np.linalg.norm(v,axis=1))
            wrist += a[0]*(p[0]-wrist)
            # Shortest-arc Slerp, invariant to equivalent q / -q samples.
            local = local*Rotation.from_rotvec(a[1:,None]*(local.inv()*rel).as_rotvec())
        prev, prev_q, last = p[0], rel, t
        yield (t, *fk(wrist,local,bones))


def variants(samples, bones):
    yield 'raw', samples
    yield 'length_only', [None if s is None else
        (s[0], *fk(s[1][0], local_rotations(s[2]), bones))
        for s in samples]
    for hz in (1, 2, 4):
        for gain in (0, 2, 8):
            yield f'{hz}Hz_gain{gain}', list(filtered(samples,bones,hz,gain))


def deviation(v):
    mid = np.median(v)
    return dict(median=float(mid),mad=float(np.median(np.abs(v-mid))),p95=float(np.percentile(v,95)))


def evaluate(calibration, samples):
    bones = calibrate(calibration)
    valid = [s for s in samples if s is not None]
    if len(valid)<2:
        raise ValueError('too few observations')
    out = dict(valid=len(valid),invalid_observations=len(samples)-len(valid),variants={})
    for label, stream in variants(samples,bones):
        p = np.stack([s[1] for s in stream if s is not None])
        dist = np.linalg.norm(p[:,TIPS]-np.median(p[:,TIPS],axis=0),axis=2)*1000
        err = np.linalg.norm(p[:,1:]-p[:,PARENT],axis=2)-np.linalg.norm(bones,axis=1)
        out['variants'][label] = dict(tip_scatter_mm=[deviation(x) for x in dist.T],
                                     max_length_error_mm=float(np.abs(err).max()*1000))
    return out


if __name__ == '__main__':
    cli = argparse.ArgumentParser(description='Independent open-hand calibration and stationary development hold only')
    cli.add_argument('open',type=Path)
    cli.add_argument('hold',type=Path)
    cli.add_argument('side', choices=['Left','Right'])
    args = cli.parse_args()
    if args.open.samefile(args.hold):
        cli.error('separate calibration and hold inputs required')
    def read(path):
        with path.open(encoding='utf-8-sig') as f:
            return list(frames(map(json.loads,f),args.side))
    print(json.dumps(evaluate(read(args.open),read(args.hold)),allow_nan=False))
