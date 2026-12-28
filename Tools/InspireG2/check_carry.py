"""Independent checks on the RH5DG2 R3 offline motion.csv benchmark.

The CSV reports SI quantities at 40 Hz. Object z is height above support.
We measure lift, carry, slip and fall from the kinematics, not the phase name.
No device, Unity runtime or external Python package is required.
"""
import argparse
import csv
import hashlib
import io
import json
import math
from pathlib import Path
from types import SimpleNamespace


REQUIRED = ('box_carry', 'cylinder_carry', 'box_slip', 'cylinder_slip', 'empty', 'lost')
FLAGS = ('valid', 'grip', 'supported', 'slipping', 'released', 'dropped')
SCALARS = ('time', 'hand_x', 'hand_y', 'hand_z', 'obj_x', 'obj_y', 'obj_z',
           'vx', 'vy', 'vz', 'mass', 'mu', 'limit_N', 'slip_m')
FIELDS = ('trial', 'frame', 'shape', 'phase', 'contacts') + FLAGS + SCALARS
DT, SUBSTEPS, G = .025, 10, 9.81
HEIGHT, CARRY, SLIP = .04, .05, .004
POS_TOL, SPEED_TOL = .00005, .001  # 50 micrometres, 1 mm/s
BOX = (-.38, -.23, .90)
# Cylinder at 38 mm diameter, palm proxy radius 6 mm; centres 11 mm apart
# vertically. The force axis is the surface normal, not the cylinder spine.
AXIS = {'box': tuple(v/math.hypot(*BOX) for v in BOX),
        'cylinder': (math.sqrt(25**2-11**2)/25, 0., 11/25)}


def require(condition, rule, row=None):
    if not condition:
        prefix = '' if row is None else f'{row.trial} frame {row.frame} '
        raise ValueError(prefix + rule)


def parse(raw):
    data = csv.DictReader(io.StringIO(raw.decode('utf-8-sig'), newline=''))
    header = data.fieldnames or []
    require(len(header) == len(set(header)) and set(FIELDS) <= set(header), 'header')
    trials = {}
    for d in data:
        line = f'line {data.line_num} '
        require(None not in d and all(d[k] for k in FIELDS), line + 'missing value or extra column')
        require(all(d[k] in ('0', '1') for k in FLAGS), line + 'boolean')
        try:
            v = {k: float(d[k]) for k in SCALARS}
            frame, contacts = int(d['frame']), int(d['contacts'])
        except ValueError as exc:
            raise ValueError(line + 'numeric value') from exc
        require(all(map(math.isfinite, v.values())), line + 'nonfinite')
        row = SimpleNamespace(trial=d['trial'], frame=frame, shape=d['shape'],
                              phase=d['phase'], contacts=contacts, **v,
                              **{k: d[k] == '1' for k in FLAGS})
        row.obj = (row.obj_x, row.obj_y, row.obj_z)
        row.hand = (row.hand_x, row.hand_y, row.hand_z)
        row.vel = (row.vx, row.vy, row.vz)
        row.relative = tuple(x-y for x, y in zip(row.obj, row.hand))
        trials.setdefault(row.trial, []).append(row)
    missing = set(REQUIRED) - trials.keys()
    require(not missing, 'missing trials ' + ', '.join(sorted(missing)))
    return trials


def check_frames(rows):
    first = rows[0]
    last_phase = 'lost' if first.trial == 'lost' else 'slip' if first.trial.endswith('_slip') else 'release'
    for n, r in enumerate(rows):
        require(r.frame == n and abs(r.time - n * DT) < 2e-6, 'sequence', r)
        if first.trial in REQUIRED:
            phase = ('ready' if n < 32 else 'close' if n < 112 else 'lift' if n < 172
                     else 'carry' if n < 240 else last_phase)
            require(r.phase == phase, 'phase schedule', r)
        require(r.shape == first.shape and r.shape in ('box', 'cylinder'), 'shape', r)
        require(.01 <= r.mass <= 1 and r.mass == first.mass and 0 <= r.mu <= 1.5 and
                0 <= r.contacts <= 38 and min(r.limit_N, r.slip_m) >= 0,
                'mass or contact scalar', r)
        require(r.obj_z >= -POS_TOL and (not r.supported or r.obj_z <= POS_TOL), 'support', r)
        require(not r.grip or r.valid and r.contacts >= 2, 'grip without valid opposition', r)
        require(not (r.released and r.dropped) and not ((r.released or r.dropped) and r.grip),
                'contradictory event', r)
        require(r.mu > 0 or r.limit_N == 0, 'zero friction with nonzero capacity', r)
        if not n:
            continue
        a = rows[n-1]
        # For a smooth step the displacement must agree with the two endpoint
        # velocities. Permit impulse loss at table impact, but not teleportation.
        require(math.dist(r.obj, a.obj) <= DT*max(math.hypot(*a.vel), math.hypot(*r.vel))+.001,
                'position jump', r)
        if not r.supported:
            for x, y, u, v in zip(a.obj, r.obj, a.vel, r.vel):
                require(min(u, v)*DT-.0003 <= y-x <= max(u, v)*DT+.0003,
                        'velocity/position mismatch', r)
        if a.grip and r.grip and not a.supported and not r.supported:
            # Independent impulse balance: take measured momentum change,
            # subtract gravity, then split into normal and tangential loads.
            # This bounds the average over ten substeps without duplicating
            # the solver's instantaneous friction decision.
            force = [r.mass * (v-u)/DT for u,v in zip(a.vel, r.vel)]
            force[2] += r.mass*G
            axis = AXIS[r.shape]
            normal = sum(x*y for x,y in zip(axis, force))
            tangent = math.hypot(*(x-normal*y for x,y in zip(force, axis)))
            require(tangent <= r.limit_N + .001, 'insufficient traction for measured acceleration', r)
            require(abs(normal)*r.mu <= r.limit_N + .001, 'insufficient normal load', r)
            shift = math.dist(r.relative, a.relative)
            if not r.slipping:
                require(shift < POS_TOL, 'unreported slip', r)
            elif r.trial in REQUIRED:
                # The low-friction controls slip in one direction while the
                # wrist is stationary. Compare motion with the reported sum.
                require(abs(r.slip_m-a.slip_m-shift) < POS_TOL, 'slip trace mismatch', r)
    require(first.supported and abs(first.obj_z) <= POS_TOL, 'initial support', first)
    if first.trial in REQUIRED:
        require(len(rows) == 300, 'expected 300 samples', first)
    if first.trial.startswith(('box_', 'cylinder_')):
        require(first.trial.startswith(first.shape + '_'), 'shape/trial mismatch', first)


def check_fall(rows, event):
    # The event step may contain a partial contact impulse. Starting at its
    # measured velocity, the following airborne steps must be ballistic.
    hit = next((r for r in rows[event.frame+1:] if r.supported), None)
    require(hit is not None, 'no landing', event)
    require(hit.frame-event.frame >= 3, 'insufficient airborne samples', event)
    max_residual = 0.
    for r in rows[event.frame+1:hit.frame]:
        t = r.time-event.time
        expected_v = (event.vx, event.vy, event.vz - G*t)
        # Semi-implicit Euler, z[n] = z0 + v0*t - g*t*(t+h)/2.
        predicted = (event.obj_x + event.vx*t, event.obj_y + event.vy*t,
                     event.obj_z + event.vz*t - .5*G*t*(t + DT/SUBSTEPS))
        residual = math.dist(r.obj, predicted)
        max_residual = max(max_residual, residual)
        require(math.dist(r.vel, expected_v) <= SPEED_TOL and residual <= POS_TOL, 'ballistic fall', r)
    a = rows[hit.frame-1]
    require(a.obj_z + a.vz*DT - .5*G*DT*(DT+DT/SUBSTEPS) <= POS_TOL, 'premature landing', hit)
    require(not any(r.grip for r in rows[event.frame:]), 'reattached after event', event)
    require(all(r.supported and math.hypot(*r.vel) <= SPEED_TOL for r in rows[-5:]),
            'did not come to rest', rows[-1])
    return dict(landing_frame=hit.frame, ballistic_samples=hit.frame-event.frame-1,
                worst_ballistic_delta_mm=1000*max_residual)


def check_trial(rows):
    check_frames(rows)
    name = rows[0].trial
    peak = max(r.obj_z for r in rows)
    summary = dict(frames=len(rows), shape=rows[0].shape, peak_height_mm=1000*peak)
    if name not in REQUIRED:
        return dict(summary, scope='frame consistency only')
    events = [r for r in rows if r.dropped or r.released]
    if name == 'empty':
        require(not events and not any(r.grip for r in rows), 'unexpected empty-hand grip', rows[0])
        require(max(r.hand_z for r in rows) > HEIGHT and max(r.hand_y for r in rows) > CARRY
                and all(r.supported and math.hypot(*r.obj) < POS_TOL for r in rows),
                'empty-hand control', rows[0])
        return summary
    require(len(events) == 1, 'expected one release or drop', rows[0])
    end = events[0]
    grip = next((r for r in rows if r.grip), None)
    require(grip is not None and grip.supported, 'acquisition on table', rows[0])
    lift = next((r for r in rows if r.obj_z > HEIGHT and not r.supported and r.grip), None)
    require(lift is not None and grip.frame < lift.frame < end.frame, 'no measured lift', end)
    require(all(r.grip for r in rows[grip.frame:end.frame]), 'grip discontinuity', end)
    require(all(r.supported for r in rows[:grip.frame]), 'motion without grasp', grip)
    require(end.obj_z > .01 and not end.supported, 'not an airborne event', end)
    summary.update(grip_frame=grip.frame, lift_frame=lift.frame, event_frame=end.frame,
                   event='released' if end.released else 'dropped', **check_fall(rows, end))
    carry = name.endswith('_carry')
    require(carry == end.released, 'event type', end)
    if carry:
        last = rows[end.frame-1]
        delta = math.dist(lift.obj[:2], last.obj[:2])
        require(delta > CARRY and last.obj_z > HEIGHT, 'net airborne transport', last)
        drift = max(math.dist(r.relative, lift.relative) for r in rows[lift.frame:end.frame])
        require(drift <= SLIP, 'not following hand', last)
        require(end.valid and end.phase == 'release', 'uncommanded release', end)
        summary.update(net_carry_mm=delta*1000, worst_relative_drift_mm=drift*1000)
    elif name == 'lost':
        require(not end.valid and end.phase == 'lost', 'drop without tracking loss', end)
    else:
        start = next((r for r in rows[lift.frame:end.frame] if r.slipping), None)
        require(start is not None and start.mu < .5*lift.mu and start.phase == 'slip',
                'missing low-friction slip', end)
        # End frame can include a fraction of ballistic flight after detachment.
        offset = math.dist(rows[start.frame-1].relative, end.relative)
        measured = max(r.slip_m for r in rows[start.frame:end.frame+1])
        require(offset > SLIP and SLIP < measured <= offset + POS_TOL, 'insufficient measured slip', end)
        require(end.valid and end.phase == 'slip', 'drop unrelated to slip', end)
        summary.update(slip_start_frame=start.frame, friction_before=lift.mu, friction_after=start.mu,
                       relative_shift_mm=offset*1000, reported_slip_mm=measured*1000)
    return summary


def audit(raw):
    report = dict(status='FAIL', scope='offline R3 translational simulation',
                  sha256=hashlib.sha256(raw).hexdigest(), trials={}, errors=[])
    try:
        trials = parse(raw)
        for name, rows in trials.items():
            try:
                report['trials'][name] = check_trial(rows)
            except ValueError as exc:
                report['errors'].append(str(exc))
    except (ValueError, csv.Error) as exc:
        report['errors'].append(str(exc))
    if not report['errors']:
        report['status'] = 'PASS'
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('csv', type=Path)
    parser.add_argument('--out', type=Path)
    args = parser.parse_args()
    if args.out and args.out.resolve() == args.csv.resolve():
        parser.error('Output must not overwrite the input CSV')
    try:
        result = audit(args.csv.read_bytes())
        text = json.dumps(result, indent=2, allow_nan=False)
        if args.out:
            args.out.write_text(text + '\n', encoding='utf-8')
        print(text)
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
    raise SystemExit(0 if result['status'] == 'PASS' else 2)
