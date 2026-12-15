"""Audit one R5 ball trial, from tabletop approach through release (SI, 40 Hz).

Use the preceding 25 ms of hand impulses and the endpoint pose, velocity and
RH5DG2 feedback angles. No simulator imports. Every gate remains active under -O.
"""
import argparse
import csv
import hashlib
import io
import itertools
import json
import math
from pathlib import Path
from types import SimpleNamespace

from check_dexterity import (DT, G, HI, INERTIA, LO, MASS, MODEL, RADIUS, Pads,
                             norm, require, rotation, scale, sub)


PHASES = ('rest', 'approach', 'grasp', 'lift', 'carry', 'shift', 'turn', 'walk',
          'lower', 'release', 'retreat')
AXES = {k: ('xyzw' if k in ('wr', 'q') else 'xyz')
        for k in ('w', 'wr', 'p', 'q', 'v', 'o', 'i', 't')}
DRIVES = tuple('j'+str(k) for k in range(13))
FIELDS = {'trial', 'phase', 'frame', 'time', 'mask', 'ground', 'pen', *DRIVES}
FIELDS.update(k+c for k, axes in AXES.items() for c in axes)
PAD = .006
FINGERS = ('thumb', 'index', 'middle')


def parse(raw):
    reader = csv.DictReader(io.StringIO(raw.decode('utf-8-sig'), newline=''), strict=True)
    header = reader.fieldnames or ()
    require(len(header) == len(FIELDS) and set(header) == FIELDS, 'header')
    rows = []
    for d in reader:
        line = f'line {reader.line_num}: '
        require(None not in d and all(d.values()), line+'missing or extra field')
        require(d['trial'] == 'ball', line+'expected ball trial')
        require(d['ground'] in ('0', '1'), line+'invalid ground')
        try:
            f = {k: float(v) for k, v in d.items() if k not in ('trial', 'phase')}
            r = SimpleNamespace(trial=d['trial'], phase=d['phase'], frame=int(d['frame']),
                                time=f['time'], ground=int(d['ground']),
                                pen=f['pen'], mask=int(d['mask']))
        except ValueError as exc:
            raise ValueError(line+'invalid numeric field') from exc
        require(all(map(math.isfinite, f.values())), line+'nonfinite')
        require(len(rows) == r.frame and abs(r.time-DT*r.frame) < .00002, 'discontinuous clock', r)
        for k, axes in AXES.items():
            setattr(r, k, tuple(f[k+c] for c in axes))
        r.j = tuple(f[k] for k in DRIVES)
        require(all(a-1e-6 <= x <= b+1e-6 for a, x, b in zip(LO, r.j, HI)), 'joint limits', r)
        require(0 <= r.mask < 256 and 0 <= r.pen < .004, 'mask or penetration', r)
        require(abs(norm(r.q)-1) < 2e-5 and abs(norm(r.wr)-1) < 2e-5, 'quaternion norm', r)
        require(max(norm(r.p), norm(r.w)) < 5 and norm(r.v) < 5 and norm(r.o)*DT < math.pi,
                'out of workspace or angular aliasing', r)
        if not r.mask:
            require(norm(r.i) < 1e-7 and norm(r.t) < 1e-8, 'impulse without contact', r)
        rows.append(r)
    groups = [(phase, list(part)) for phase, part in itertools.groupby(rows, lambda r: r.phase)]
    require(tuple(k for k, _ in groups) == PHASES, 'missing, repeated or out-of-order phase')
    return rows, dict(groups)


def add(a, b):
    return tuple(x+y for x, y in zip(a, b))


def cross(a, b):
    x, y, z = a
    u, v, w = b
    return y*w-z*v, z*u-x*w, x*v-y*u


def transform(q, v):
    # v + 2 * u x (u x v + w*v), u = quaternion vector part.
    return add(v, scale(cross(q[:3], add(cross(q[:3], v), scale(v, q[3]))), 2))


def degrees(a, b):
    return math.degrees(norm(rotation(a, b)))


def spin(rows):
    """Signed swing-twist rotation around WORLD +X, independent of q/-q.

    Cross-check against world-frame angular increments. The shortest endpoint
    angle is meaningful only modulo a full turn. Sum of absolute steps is
    diagnostic only, never a gate for large rotation.
    """
    x, y, z, w = rows[0].q
    prev = signed = projected = path = peak_swing = rate = 0.
    for a, b in zip(rows, rows[1:]):
        u, v, s, t = b.q
        # X component and scalar of q_b * conjugate(q_start).
        i, j = w*u-t*x-v*z+s*y, x*u+y*v+z*s+w*t
        swing = 2*math.acos(min(1., math.hypot(i, j)))
        require(swing < math.pi/2, 'off-axis swing', b)
        peak_swing = max(peak_swing, swing)
        angle = 2*math.atan2(i, j)
        signed += math.remainder(angle-prev, 2*math.pi)
        prev = angle
        step = rotation(a.q, b.q)
        projected += step[0]
        path += norm(step)
        rate += DT*.5*(a.o[0]+b.o[0])
    return dict(twist_x_deg=math.degrees(signed), projected_x_deg=math.degrees(projected),
                angular_rate_x_deg=math.degrees(rate), unsigned_path_deg=math.degrees(path),
                endpoint_deg=degrees(rows[0].q, rows[-1].q),
                peak_swing_deg=math.degrees(peak_swing))


def large_rotation(rows):
    s = spin(rows)
    require(s['twist_x_deg'] > 360 and s['projected_x_deg'] > 360,
            'insufficient signed X rotation (strictly more than one revolution required)')
    require(s['angular_rate_x_deg'] > 360 and
            abs(s['angular_rate_x_deg']-s['projected_x_deg']) < max(6., .05*s['twist_x_deg']),
            'spin rate disagrees with orientation')
    return s


def dynamics(rows):
    p_err = l_err = 0.
    airborne = 0
    for a, b in zip(rows, rows[1:]):
        require(math.dist(a.w, b.w) < .025 and degrees(a.wr, b.wr) < .01, 'wrist jumped', b)
        require(max(map(abs, sub(a.j, b.j))) <= .5, 'joint jumped', b)
        require(b.p[2] >= RADIUS-.002, 'under deck', b)
        delta_v = sub(sub(b.v, a.v), (0., 0., -G*DT))
        reaction = sub(scale(delta_v, MASS), b.i)
        if b.ground:
            require(min(a.p[2], b.p[2])-RADIUS < .003 and reaction[2] >= -2e-6
                    and norm(reaction[:2]) <= 1.5*max(0., reaction[2]) + 2e-6,
                    'impossible support', b)
        else:
            # In flight, hand impulses and gravity account for linear momentum.
            # The isotropic ball inertia is constant in the world frame.
            airborne += 1
            dp = norm(reaction)
            dl = math.dist(scale(sub(b.o, a.o), INERTIA), b.t)
            require(dp < 2e-6, 'linear impulse error', b)
            require(dl < 2e-8, 'angular impulse error', b)
            p_err, l_err = max(p_err, dp), max(l_err, dl)
        # Integration error includes the unknown time of impact in the frame.
        for delta, start, end, tol, what in (
                (sub(b.p, a.p), a.v, b.v, .0004, 'translation'),
                (rotation(a.q, b.q), a.o, b.o, .012, 'rotation')):
            mid = scale(add(start, end), DT*.5)
            if b.ground and what == 'translation':
                # Gravity can cancel part of a normal impulse between endpoints.
                tol += .125*G*DT*DT
            require(math.dist(delta, mid) <= .58*DT*math.dist(start, end)+tol,
                    what+' integration', b)
    return dict(airborne_frames=airborne, max_linear_error_Ns=p_err,
                max_angular_error_Nms=l_err,
                max_penetration_mm=1000*max(r.pen for r in rows))


def support(r):
    return (r.mask & 7).bit_count()


def delivery(rows, phases):
    rest, grasp = phases['rest'], phases['grasp']
    lift, carry = phases['lift'], phases['carry']
    release, retreat = phases['release'], phases['retreat']
    require(all(r.ground and not r.mask and abs(r.p[2]-RADIUS) < .001 for r in rest),
            'initial object must rest ungripped on deck')
    require(math.dist(rest[0].p, phases['approach'][-1].p) < .003, 'object moved before grasp')
    require(math.dist(rest[-1].w, phases['approach'][-1].w) > .004, 'no approach')
    require(any(r.ground and support(r) >= 2 for r in grasp) and support(grasp[-1]) == 3,
            'no supported grasp before lift')
    height = lift[-1].p[2]-RADIUS
    distance = math.dist(lift[-1].p[:2], carry[-1].p[:2])
    require(height > .040, 'lift below 40 mm')
    require(math.dist(lift[-1].w[:2], carry[-1].w[:2]) > .050, 'no wrist transport')
    require(distance > .050, 'carry below 50 mm')
    require(all(r.p[2]-RADIUS > .025 and not r.ground for r in carry), 'table-assisted carry')
    require(min(r.p[2] for r in phases['lower']) < carry[-1].p[2]-.02, 'no lowering')
    require(all(support(r) >= 2 for r in rows[lift[0].frame:phases['lower'][-1].frame+1]),
            'lost load between lift and lowering')
    require(any(r.mask == 0 for r in release) and all(not r.mask for r in retreat),
            'no release or reattached during withdrawal')
    withdrawal = math.dist(retreat[-1].w, release[-1].w)
    require(withdrawal > .01, 'no wrist withdrawal')
    require(all(r.ground and abs(r.p[2]-RADIUS) < .001 for r in retreat[-5:]), 'no final support')
    require(math.dist(retreat[-1].p[:2], rest[0].p[:2]) > .035, 'no delivered displacement')
    require(all(support(r) == 0 for r in phases['approach']), 'premature grip')
    return dict(lift_mm=height*1000, carry_xy_mm=distance*1000,
                retreat_roll_mm=1000*math.dist(retreat[-1].p, release[-1].p),
                withdrawal_mm=withdrawal*1000,
                delivered_xy_mm=1000*math.dist(retreat[-1].p[:2], rest[0].p[:2]))


def all_pads(rows, model):
    low, high, least_opposed = math.inf, -math.inf, -1.
    for r in rows:
        r.pads = tuple(add(r.w, transform(r.wr, v)) for v in model.centres(r.j))
        r.gaps = tuple(math.dist(p, r.p) - RADIUS - PAD for p in r.pads)
        if r.phase not in ('grasp', 'lift', 'carry', 'shift', 'turn', 'walk', 'lower'):
            continue
        if r.phase in ('lift', 'carry', 'shift', 'turn', 'walk', 'lower'):
            require((r.mask & 1) and (r.mask & 6), 'missing opposing digits', r)
            normals = [sub(p, r.p) for p in r.pads]
            require(min(map(norm, normals)) > 1e-6, 'pad inside object', r)
            thumb = normals[0]
            best = min(sum(x*y for x, y in zip(thumb, normals[k]))/(norm(thumb)*norm(normals[k]))
                       for k in (1, 2) if r.mask & (1 << k))
            require(best < -.4, 'not opposed', r)
            least_opposed = max(least_opposed, best)
        for k, gap in enumerate(r.gaps):
            if not (r.mask & (1 << k)):
                continue
            # mask denotes a positive contact impulse during the frame. A
            # departing finger need only touch at the beginning of this frame.
            last = rows[max(0, r.frame-1)].gaps[k]
            require(gap > -.004 and min(gap, last) < .00035, 'FK contact mismatch', r)
            low, high = min(low, gap), max(high, gap)
    require(math.isfinite(low), 'no active finger geometry')
    require(min(rows[0].gaps) > .0001 and min(rows[-1].gaps) > .0001, 'no physical clearance')
    return dict(contact_gap_range_mm=(low*1000, high*1000),
                minimum_opposition_angle_deg=math.degrees(math.acos(max(-1., least_opposed))),
                initial_clearance_mm=1000*min(rows[0].gaps),
                final_clearance_mm=1000*min(rows[-1].gaps))


def handoff(walk):
    """A load-bearing digit leaves and comes back while the other two hold."""
    events = []
    for k, digit in enumerate(FINGERS):
        for absent, part in itertools.groupby(walk, lambda r: not (r.mask & (1 << k))):
            interval = list(part)
            if not absent or len(interval) < 2:
                continue
            begin = interval[0].frame - walk[0].frame
            end = begin + len(interval)
            if not begin or end == len(walk):
                continue
            if support(walk[begin-1]) != 3 or support(walk[end]) != 3:
                continue
            gap = max(r.gaps[k] for r in interval)
            move = max(math.dist(r.pads[k], walk[begin-1].pads[k]) for r in interval)
            if gap >= .0002 and move >= .0003:
                events.append(dict(digit=digit, off_frame=interval[0].frame,
                                   regrip_frame=walk[end].frame,
                                   max_gap_mm=1000*gap, pad_motion_mm=1000*move))
    events.sort(key=lambda e: e['off_frame'])
    require(len({e['digit'] for e in events}) >= 2, 'two distinct FK-confirmed finger exchanges required')
    # Consecutive contacts by one digit count as one switch, not arbitrarily
    # many events generated by a dithering contact threshold.
    alternating = [digit for digit, _ in itertools.groupby(e['digit'] for e in events)]
    require(all(alternating.count(digit) >= 6 for digit in ('index', 'middle')),
            'at least six alternating regrips per finger required')
    return events


def in_hand(phases):
    carry = phases['carry'][-1]
    shift, turn, walk = (phases[k] for k in ('shift', 'turn', 'walk'))
    active = shift + turn + walk
    max_drift = max(math.dist(carry.w, r.w) for r in active)
    max_angle = max(degrees(carry.wr, r.wr) for r in active)
    require(max_drift < 1e-5 and max_angle < .01, 'wrist moved during manipulation')
    require(all(not r.ground and r.p[2] > RADIUS+.02 for r in active), 'external support during manipulation')
    delta = math.dist(carry.p, shift[-1].p)
    require(delta >= .004, 'no fixed-wrist translation')
    require(sum(math.dist(carry.pads[k], shift[-1].pads[k]) > .002 for k in range(3)) >= 2,
            'no active translation by fingers')
    require(degrees(shift[-1].q, turn[-1].q) >= 5, 'no initial rotation')
    require(sum(math.dist(shift[-1].pads[k], turn[-1].pads[k]) > .0005 for k in range(3)) >= 2,
            'no active rotation by fingers')
    events = handoff(walk)
    spin_report = large_rotation([shift[-1]] + turn + walk)
    gait = spin([turn[-1]] + walk)
    require(gait['twist_x_deg'] > 30 and gait['projected_x_deg'] > 30,
            'no sustained spin during exchanges')
    counts = {digit: sum(e['digit'] == digit for e in events) for digit in ('index', 'middle')}
    return dict(shift_mm=1000*delta, wrist_drift_mm=1000*max_drift, wrist_drift_deg=max_angle,
                walk_center_excursion_mm=1000*max(math.dist(turn[-1].p, r.p) for r in walk),
                regrips_per_finger=counts, signed_full_turns=spin_report['twist_x_deg']/360.,
                exchanges=len(events), regrips=events, rotation=spin_report,
                turn=spin([shift[-1]]+turn), walk=gait)


def audit(raw, model):
    out = dict(status='FAIL', scope='R5 offline single-ball transfer', errors=[],
               sha256=hashlib.sha256(raw).hexdigest(), pad_fk_model_sha256=model.digest)
    try:
        rows, phases = parse(raw)
    except (csv.Error, UnicodeError, ValueError) as exc:
        out['errors'].append(str(exc))
        return out
    out.update(frames=len(rows), phases={k: [v[0].frame, v[-1].frame] for k, v in phases.items()})
    for name, check, args in [('delivery', delivery, (rows, phases)), ('dynamics', dynamics, (rows,)),
                              ('geometry', all_pads, (rows, model)), ('in_hand', in_hand, (phases,))]:
        try:
            out[name] = check(*args)
        except (ValueError, OverflowError) as exc:
            out['errors'].append(str(exc))
            if name == 'geometry':
                break
    if not out['errors']:
        out['status'] = 'PASS'
    return out


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('csv', type=Path)
    parser.add_argument('--model', type=Path, default=MODEL)
    parser.add_argument('--out', type=Path)
    args = parser.parse_args()
    if args.out and args.out.resolve() in (args.csv.resolve(), args.model.resolve()):
        parser.error('output must not overwrite input')
    try:
        result = audit(args.csv.read_bytes(), Pads(args.model))
        data = json.dumps(result, indent=2, allow_nan=False)
        if args.out:
            args.out.write_text(data+'\n', encoding='utf-8')
        print(data)
    except (OSError, ValueError, KeyError, TypeError) as exc:
        parser.error(str(exc))
    raise SystemExit(0 if result['status'] == 'PASS' else 2)
