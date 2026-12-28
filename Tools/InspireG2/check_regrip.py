"""Offline R5 acceptance for the spool, perforated sphere and reverse / pick-up-again recordings."""
import argparse
import itertools
import json
import math
from pathlib import Path
import sys

from verify_record import inspect, require


def vec(v):
    return tuple(v[k] for k in 'xyz')


def p(row):
    return vec(row['solid']['item']['p'])


def wrist(row):
    return vec(row['solid']['wrist'])


def relative(row):
    # The fixed orientation is checked in verify_record. Norms are invariant
    # under the common world-to-wrist rotation.
    return tuple(a-b for a, b in zip(p(row), wrist(row)))


def mask(row):
    return row['solid']['mask'] & 7


def delta(a, b):
    """World-frame rotation vector (degrees), shortest hemisphere each tick."""
    x, y, z, w = (a['solid']['item']['q'][k] for k in 'xyzw')
    u, v, s, t = (b['solid']['item']['q'][k] for k in 'xyzw')
    q = (w*u-t*x-v*z+s*y, w*v-t*y-s*x+u*z, w*s-t*z-u*y+v*x)
    d = w*t+x*u+y*v+z*s
    length = math.hypot(*q)
    scale = math.copysign(math.degrees(2*math.atan2(length, abs(d))), d)
    return tuple(c*scale/length for c in q) if length else (0., 0., 0.)


def exchanges(rows):
    # Require loss of finger load AND measured simulated pad separation, then
    # reloading, with the other two digits supporting the object throughout.
    result = []
    index = 0
    for bits, part in itertools.groupby(rows, mask):
        group = list(part)
        begin = index
        index += len(group)
        if bits == 7:
            continue
        require(bits in (5, 3) and len(group) >= 2 and begin and index < len(rows)
                and mask(rows[begin-1]) == mask(rows[index]) == 7, 'incomplete finger exchange')
        digit = 1 if bits == 5 else 2
        pads = [r['feedback']['contacts'][digit] for r in group]
        require(all(c['finger'] == digit and c['valid'] for c in pads), 'invalid pad sample')
        gap = max(c['gap'] for c in pads)
        first = vec(rows[begin-1]['feedback']['contacts'][digit]['center'])
        travel = max(math.dist(first, vec(c['center'])) for c in pads)
        require(gap >= .0002 and travel >= .0003, 'unloading without pad movement')
        result.append(dict(digit=digit, off=group[0]['input']['frame'],
                           restored=rows[index]['input']['frame'], peak_gap_mm=gap*1000))
    return result


def release(lower, opening, retreat):
    require(lower[-1]['solid']['ground'] and mask(lower[-1]) == 7,
            'object lost before touchdown')
    clear = opening[-12:] + retreat
    require(len(opening) >= 12 and all(r['solid']['ground'] and not r['solid']['mask']
            and not r['solid']['meshContacts'] for r in clear), 'release incomplete')
    withdrawn = math.dist(relative(clear[0]), relative(clear[-1]))
    require(withdrawn > .06 and max(math.dist(p(r), p(clear[0])) for r in clear) < .001,
            'object follows retreat')
    return withdrawn*1000


def audit(path, model, spool, bead=False):
    summary = inspect(path, model)
    with path.open(encoding='utf-8-sig') as f:
        rows = [json.loads(line) for line in f]
    require(rows[0]['setup']['arena'] == (9 if spool else 10 if bead else 8), 'wrong experiment')
    require(all(r['segment'] == rows[0]['segment'] and not r['boundary']
                and r['feedback']['valid'] for r in rows), 'interrupted segment')
    groups = [(key, list(g)) for key, g in itertools.groupby(rows, lambda r: r['setup']['request'])]
    order = 'rest approach grasp lift carry shift turn walk '
    order += 'center lower release retreat' if spool else 'lower release retreat' if bead else (
        'lower release retreat realign descend regrip relift return lower release retreat')
    require([k for k, _ in groups] == order.split(), 'missing or reordered operation')
    phases = [g for _, g in groups]
    rest, approach, grasp, lift, carry, shift, turn, walk = phases[:8]
    require(all(not r['solid']['mask'] and r['solid']['ground'] for r in rest + approach)
            and mask(grasp[-1]) == 7, 'not a free pick-up')
    max_step = max(math.dist(p(a), p(b)) for a, b in zip(rows, rows[1:]))
    max_spin = max(math.hypot(*delta(a, b)) for a, b in zip(rows, rows[1:]))
    require(max_step < .005 and max_spin < 3, 'object pose discontinuity')
    active = shift + turn + walk + (phases[8] if spool else [])
    held = lift + carry + active
    require(all(not r['solid']['ground'] and not r['solid']['wall']
                and mask(r) in (3, 5, 7) for r in held), 'support lost or external contact')
    drift = max(math.dist(wrist(carry[-1]), wrist(r)) for r in active)
    shift_m = math.dist(relative(carry[-1]), relative(shift[-1]))
    distance = math.dist(p(lift[-1])[:2], p(carry[-1])[:2])
    require(drift < .00001 and .004 <= shift_m <= .007, 'fixed-wrist translation')
    require(p(lift[-1])[2]-p(rest[0])[2] > .06 and distance > .08, 'lift or carry')
    require(summary['peak_penetration_mm'] < 1.5, 'excess penetration')
    events = exchanges(walk)
    require(len(events) >= (4 if spool else 6) and {e['digit'] for e in events} == {1, 2},
            'insufficient finger exchanges')
    # Integrate signed world angular increments. Never sum absolute angles
    # to pass a reversal, and never count rotation of the wrist.
    axis = 2 if spool else 0
    seq = [shift[-1]] + turn + walk
    angles = list(itertools.accumulate((delta(a, b)[axis] for a, b in zip(seq, seq[1:])),
                                      initial=0.))
    forward, reverse = angles[len(turn)], angles[-1]-angles[len(turn)]
    if bead:
        velocity_angle = math.degrees(sum(vec(r['solid']['omega'])[0] * .025 for r in walk))
        require(reverse > 360 and abs(velocity_angle-reverse) < 5 and len(events) >= 20 and
                all(a['digit'] != b['digit'] for a,b in zip(events,events[1:])), 'mesh rotation or handoff')
    else:
        require(forward > 15 and reverse < (-35 if spool else -100), 'insufficient reversal')
    result = {k: summary[k] for k in ('sha256', 'frames', 'triangle_checks', 'mesh_contacts',
              'mesh_contact_frames', 'peak_center_rise_mm', 'peak_penetration_mm', 'wrist_travel_mm')}
    result.update(max_step_mm=max_step*1000, max_step_deg=max_spin,
                  wrist_drift_mm=drift*1000, relative_shift_mm=shift_m*1000,
                  carry_mm=distance*1000, axis='Z' if spool else 'X', turn_deg=forward,
                  reverse_deg=reverse, signed_range_deg=[min(angles), max(angles)],
                  exchanges=len(events), events=events,
                  retreat_mm=[release(*phases[9 if spool else 8:12 if spool else 11])])
    if bead:
        result['walk_deg'] = result.pop('reverse_deg')
        result['rate_integral_deg'] = velocity_angle
    if spool or bead:
        require(all(r['solid']['triangleChecks'] and r['solid']['meshContacts']
                    for r in held), 'mesh support missing')
    else:
        align, descend, grip, relift, back = phases[11:16]
        resting = phases[10] + align + descend
        require(math.hypot(*p(rows[0])[:2]) > .03, 'no spawn offset')
        require(all(r['solid']['ground'] and not r['solid']['mask'] for r in resting)
                and not mask(grip[0]) and mask(grip[-1]) == 7, 'no independent regrip')
        drift = max(math.dist(p(r), p(resting[0])) for r in resting + [grip[0]])
        height = p(relift[-1])[2]-p(grip[0])[2]
        distance = math.dist(p(relift[-1])[:2], p(back[-1])[:2])
        error = math.dist(p(rows[0]), p(rows[-1]))
        require(drift < .001 and height > .06 and distance > .08 and error < .002 and
                all(mask(r) == 7 and not r['solid']['ground'] and not r['solid']['wall']
                    for r in relift + back), 'same-body return failed')
        result['retreat_mm'].append(release(*phases[-3:]))
        result.update(rest_drift_mm=drift*1000, relift_mm=height*1000,
                      return_mm=distance*1000, return_error_mm=error*1000)
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('spool', type=Path)
    parser.add_argument('reacquire', type=Path)
    parser.add_argument('bead', type=Path)
    parser.add_argument('--model', type=Path, default=Path(__file__).resolve().parents[2] /
                        'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json')
    args = parser.parse_args()
    try:
        print(json.dumps(dict(bead=audit(args.bead, args.model, False, True), spool=audit(args.spool, args.model, True),
                              reacquire=audit(args.reacquire, args.model, False)),
                         indent=2, allow_nan=False))
    except (OSError, ValueError, KeyError, TypeError, IndexError) as exc:
        sys.exit('R5 regrip: ' + str(exc))
