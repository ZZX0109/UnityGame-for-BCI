"""Independent URDF FK and coverage audit for the Unity Inputs.Clip synthetic regression.
Default produces a report only. --strict exits 2 on any failed gate.
Do not apply these accuracy thresholds to human trajectories or DB8.
"""
import argparse
import csv
from hashlib import sha256
import json
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as et

import numpy as np

# Frozen software tolerances, mm except for angular limits in radians.
URDF_SHA = '26b8f5f1584bd626fee00d7420880f00a8348532b0c3278559d8ce61a2096805'
N = 960
INVALID = {i for i in range(N) if 430 <= i % 480 < 440 or 450 <= i % 480 < 460}
OUTSIDE = set(range(850, 910))
GATES = dict(fk_mm=.003, joint_rad=1.e-6, min_level_step_mm=8., max_level_bias_mm=2.,
             max_middle_mae_mm=1., max_worst_mm=3., max_hold_sd_mm=.20,
             max_overlap_mm=.25, expected_B=N-len(INVALID)-len(OUTSIDE))
BASE_COLUMNS = set('method frame desired gap microseconds limits status mode'.split())


def rot(a, t):
    x, y, z = a
    k = np.array([[0, -z, y], [z, 0, -x], [-y, x, 0]])
    return np.eye(3)+np.sin(t)[..., None, None]*k+(1-np.cos(t)[..., None, None])*(k@k)


def vec(v):
    return np.fromstring(v, sep=' ')


def fk_gap(tree, angles, frames, method, fail):
    """Use raw joint origins, limits and mimic equations; do not load the Unity model."""
    transforms = {'right_hand_base': (np.zeros(3), np.eye(3))}
    for j in tree.findall('joint'):
        link = j.find('child').get('link')
        p, r = transforms[j.find('parent').get('link')]
        o = j.find('origin')
        p = p+r@vec(o.get('xyz'))
        for k in (2, 1, 0):
            r = r@rot(np.eye(3)[k], vec(o.get('rpy'))[k])
        if j.get('type') != 'fixed':
            m = j.find('mimic')
            a = angles[j.get('name')] if m is None else (
                angles[m.get('joint')]*float(m.get('multiplier'))+float(m.get('offset', '0')))
            lim = j.find('limit')
            violations = ((a < float(lim.get('lower'))-GATES['joint_rad']) |
                          (a > float(lim.get('upper'))+GATES['joint_rad']))
            for i in frames[violations]:
                fail(method, int(i), 'joint_limit', j.get('name'))
            r = r@rot(vec(j.find('axis').get('xyz')), a)
        transforms[link] = p, r

    def pad(name):
        p, r = transforms['right_'+name+'_force_sensor']
        return p+r@np.array([0., .001, -.005])

    return np.linalg.norm(pad('index')-pad('thumb'), axis=1)*1000-12


def score(method, rows, tree, names, fail):
    # Eligible frames are derived from the input schedule, never from mode strings.
    requested = method == 'B'
    valid = []
    counts = dict(request_B=len(rows) if requested else 0,
                  eligible_B=0, actual_B=0, executed_eligible_B=0,
                  outside_domain=0, fallback=0, invalid=0, unknown_mode=0)
    for frame, row in sorted(rows.items()):
        mode, status = row['mode'], row['status'].strip().lower()
        expected_valid = frame not in INVALID
        eligible = requested and expected_valid and frame not in OUTSIDE
        counts['eligible_B'] += int(eligible)
        if not mode:
            counts['invalid'] += 1
            if expected_valid:
                fail(method, frame, 'unexpected_invalid')
            if any(row[k] for k in names) or float(row['gap']) != -1 or not status:
                fail(method, frame, 'inconsistent_invalid')
            continue
        if not expected_valid:
            fail(method, frame, 'missing_invalid_marker')
        if mode not in ('A', 'B'):
            counts['unknown_mode'] += 1
            fail(method, frame, 'unknown_mode', mode)
            continue
        counts['actual_B'] += int(mode == 'B')
        counts['executed_eligible_B'] += int(mode == 'B' and eligible)
        if 'fallback' in status:
            counts['fallback'] += 1
            fail(method, frame, 'numerical_fallback', status)
        elif 'outside pinch' in status:
            counts['outside_domain'] += 1
            if not (requested and frame in OUTSIDE and mode == 'A'):
                fail(method, frame, 'unexpected_outside_domain')
        elif requested and frame in OUTSIDE:
            fail(method, frame, 'missing_outside_reason')
        if mode != ('B' if eligible else 'A'):
            fail(method, frame, 'unexpected_solver', mode)
        try:
            numbers = [float(row[n]) for n in (*names, 'gap', 'microseconds', 'desired')]
        except (TypeError, ValueError):
            fail(method, frame, 'bad_number')
            continue
        if not np.isfinite(numbers).all() or numbers[-2] < 0:
            fail(method, frame, 'non_finite_or_negative_time')
            continue
        valid.append((frame, row))
    eligible = counts['eligible_B']
    counts['B_coverage'] = counts['executed_eligible_B']/eligible if eligible else None
    if requested and counts['executed_eligible_B'] != GATES['expected_B']:
        fail(method, '', 'coverage', str(counts['executed_eligible_B']))
    info = dict(method=method, **counts)
    if not valid:
        fail(method, '', 'no_valid_frames')
        return info
    frames = np.array([n for n, _ in valid])
    hold = frames < 480
    values = lambda key: np.array([float(row[key]) for _, row in valid])
    gap = fk_gap(tree, {n: values(n) for n in names}, frames, method, fail)
    delta = abs(gap-values('gap')*1000)
    for j in np.flatnonzero(delta > GATES['fk_mm']):
        fail(method, int(frames[j]), 'fk_mismatch_mm', float(delta[j]))
    # Independent reference from the frozen schedule. Never use solver-reported desired.
    c = np.clip(.49-.485*np.cos(frames*.029)+.023*np.sin(frames*.089), 0, 1)
    ref = 64*(1-c)
    mid = hold & (ref > 8) & (ref < 56)
    e = abs(gap-ref)
    cost = values('microseconds')[hold]
    active = np.array([row['mode'] == 'B' for _, row in valid])
    actual_mid = mid & active
    info.update(heldout_n=int(hold.sum()), middle_n=int(mid.sum()),
                middle_mae_mm=float(e[mid].mean()) if mid.any() else None,
                middle_actual_B_n=int(actual_mid.sum()),
                middle_actual_B_mae_mm=float(e[actual_mid].mean()) if actual_mid.any() else None,
                limited=sum(bool(row['limits']) for frame, row in valid if frame < 480),
                fk_max_delta_mm=float(delta.max()))
    if hold.sum() != 460 or mid.sum() != 263:
        fail(method, '', 'heldout_count')
    if hold.any():
        info.update(worst_frame=int(frames[hold][e[hold].argmax()]), worst_mm=float(e[hold].max()),
                    min_gap_mm=float(gap[hold].min()), overlap_mm=max(0., float(-gap[hold].min())),
                    mean_us=float(cost.mean()), p95_us=float(np.percentile(cost, 95)))
    if requested:
        if actual_mid.sum() != 263 or not actual_mid.any() or e[actual_mid].mean() > GATES['max_middle_mae_mm']:
            fail(method, '', 'middle_error_or_coverage')
        for j in np.flatnonzero(hold & (e > GATES['max_worst_mm'])):
            fail(method, int(frames[j]), 'heldout_error_mm', float(e[j]))
        for j in np.flatnonzero(active & (gap < -GATES['max_overlap_mm'])):
            fail(method, int(frames[j]), 'pad_overlap_mm', float(-gap[j]))
    levels, scatter = [], []
    for i in range(5):
        start = 480+56*i+32
        sel = (frames >= start) & (frames < start+24)
        if sel.sum() != 24:
            fail(method, start, 'missing_plateau')
            continue
        level, sd = float(gap[sel].mean()), float(gap[sel].std())
        if requested:
            if sd > GATES['max_hold_sd_mm']:
                fail(method, start, 'jitter_mm', sd)
            if abs(level-(64-16*i)) > GATES['max_level_bias_mm']:
                fail(method, start, 'plateau_bias_mm', level-(64-16*i))
            if levels and levels[-1]-level < GATES['min_level_step_mm']:
                fail(method, start, 'plateau_step_mm', levels[-1]-level)
        levels.append(level)
        scatter.append(sd)
    info.update(levels_mm='|'.join(f'{level:.4f}' for level in levels),
                mean_plateau_sd_mm=float(np.mean(scatter)) if scatter else None,
                worst_plateau_sd_mm=max(scatter, default=None))
    return info

def assess(results, urdf, strict=False):
    errors = []
    summary = []
    def fail(method, frame, rule, detail=''):
        errors.append(dict(method=method, frame=frame, rule=rule, detail=detail))
    grouped = {'A': {}, 'B': {}}
    hashes = {}
    digests = {}
    try:
        csv_path = results/'ab.csv'
        digests = {'csv': sha256(csv_path.read_bytes()).hexdigest(), 'urdf': sha256(urdf.read_bytes()).hexdigest()}
        if digests['urdf'] != URDF_SHA:
            raise ValueError('URDF SHA-256 does not match the locked right hand')
        tree = et.parse(urdf)
        names = [j.get('name') for j in tree.findall('joint')
                 if j.get('type') != 'fixed' and j.find('mimic') is None]
        with csv_path.open(encoding='utf-8-sig', newline='') as f:
            reader = csv.DictReader(f)
            headers = reader.fieldnames or []
            if len(set(headers)) != len(headers) or not BASE_COLUMNS.union(names).issubset(headers):
                raise ValueError('Missing or duplicate CSV header')
            if not {'source', 'input_hash'}.issubset(headers):
                fail('', '', 'legacy_csv_unverified_identity')
            for row in reader:
                if None in row or None in row.values():
                    raise ValueError(f'CSV width at line {reader.line_num}')
                method, frame = row['method'], int(row['frame'])
                if method not in grouped or not 0 <= frame < N:
                    fail(method, frame, 'method_or_range')
                    continue
                if 'source' in row and row['source'] != 'SYNTHETIC':
                    raise ValueError('Separate non-synthetic inputs before using the Inputs.Clip benchmark')
                rows = grouped[method]
                if frame in rows or len(rows) != frame:
                    fail(method, frame, 'frame_order_or_duplicate')
                rows[frame] = row
                if 'input_hash' in row:
                    key = row['input_hash'].lower()
                    if not re.fullmatch('[a-f0-9]{64}', key):
                        fail(method, frame, 'bad_input_hash')
                    if key in hashes and hashes[key] != frame:
                        fail(method, frame, 'reused_input_hash')
                    hashes[key] = frame
        for method, rows in grouped.items():
            for frame in sorted(set(range(N))-rows.keys()):
                fail(method, frame, 'missing_frame')
        for frame in sorted(grouped['A'].keys() & grouped['B'].keys()):
            a, b = grouped['A'][frame], grouped['B'][frame]
            if a.get('input_hash', '').lower() != b.get('input_hash', '').lower():
                fail('AB', frame, 'input_mismatch')
            if bool(a['mode']) != bool(b['mode']):
                fail('AB', frame, 'validity_mismatch')
        for method, rows in grouped.items():
            summary.append(score(method, rows, tree, names, fail))
    except (ValueError, KeyError, csv.Error, OSError, et.ParseError) as exc:
        fail('', '', 'file_or_format', str(exc))
    with (results/'summary.csv').open('w', newline='', encoding='utf8') as f:
        fields = list(dict.fromkeys(['method']+[key for row in summary for key in row]))
        writer = csv.DictWriter(f, fieldnames=fields)
        writer.writeheader()
        writer.writerows(summary)
    with (results/'failures.csv').open('w', newline='', encoding='utf8') as f:
        writer = csv.DictWriter(f, fieldnames=['method', 'frame', 'rule', 'detail'])
        writer.writeheader()
        writer.writerows(errors)
    status = ('FAIL' if errors else 'PASS') if strict else 'REPORT_ONLY'
    audit = dict(status=status, benchmark='Inputs.Clip synthetic only; no human or device truth',
                 sha256=digests, gates=GATES, summary=summary, violations=len(errors),
                 rules=sorted({e['rule'] for e in errors}))
    (results/'audit.json').write_text(json.dumps(audit, indent=2, allow_nan=False), encoding='utf8')
    return audit


def inspect(path,out):
    import h5py
    with h5py.File(path,'r') as f:
        names=[x.decode() for x in f['robot/joint_names'][()]]
        ts=f['time/timestamp_ns'][()]
        q=f['robot/qpos'][()]
        core=dict(hash=sha256(path.read_bytes()).hexdigest(),keys=list(f),shape=q.shape,order=names,
          frame_valid=int(f['frame_valid'][()].sum()),median_step_ns=int(np.median(np.diff(ts))),
          right=[dict(column=i,name=n,min=float(q[:,i].min()),max=float(q[:,i].max())) for i,n in enumerate(names) if n.startswith('right_')],
          units=str(dict(f['robot/qpos'].attrs)),status='INSPECT_ONLY: no declared qpos units or pitch-to-yaw axis calibration')
        if not np.all(np.diff(ts)>0) or not np.all(np.isfinite(q)): raise ValueError('invalid HDF5 frame')
        (out/'fruit.json').write_text(json.dumps(core,indent=2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('results', type=Path)
    parser.add_argument('urdf', type=Path)
    parser.add_argument('hdf5', type=Path, nargs='?')
    parser.add_argument('--strict', action='store_true')
    args = parser.parse_args()
    if not args.results.is_dir():
        parser.error('an existing directory containing ab.csv is required')
    audit = assess(args.results, args.urdf, args.strict)
    print((args.results/'summary.csv').read_text(encoding='utf8'))
    print(audit['status'], audit['violations'], 'violations', ', '.join(audit['rules']))
    if args.hdf5:
        inspect(args.hdf5, args.results)
    return 2 if audit['status'] == 'FAIL' or 'file_or_format' in audit['rules'] else 0


if __name__ == '__main__':
    sys.exit(main())
