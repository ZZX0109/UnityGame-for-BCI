"""Recompute RH5DG2 R4 benchmark gates from 40 Hz world-frame SI samples.

Run check_dexterity.py dexterity.csv [--out audit.json]. Only the Python
standard library is used. The gates apply to the eight offline trials below.
The CSV contains sums of contact impulses over each *preceding* interval.
"""
import argparse
import csv
import hashlib
import io
import json
import math
from pathlib import Path
from types import SimpleNamespace
from functools import lru_cache


HAND = ('shift', 'turn', 'still', 'open')
TRIALS = HAND + ('roll', 'drum', 'impact', 'box')
N, DT, G = 160, .025, 9.81
MASS, RADIUS, ROLL_RADIUS = .024, .01875, .018
INERTIA = .4 * MASS * RADIUS**2
MODEL = Path(__file__).resolve().parents[2] / 'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json'
ZERO, IDENTITY = (0., 0., 0.), (0., 0., 0., 1.)
AXES = {key: ('xyzw' if key in ('wr', 'q') else 'xyz')
        for key in ('w', 'wr', 'p', 'q', 'v', 'o', 'i', 't', 'b')}
FIELDS = set('trial frame time mask ground wall peer pen'.split())
FIELDS.update(key + axis for key, axes in AXES.items() for axis in axes)
FIELDS.update('j' + str(i) for i in range(13))
# Frozen RH5DG2 drive limits including the DIP follower constraints.
LO = (0, 0, 0, -.26118, 0, -.26118) + (0,)*7
HI = (1.3089969,)*3 + (.26118, 1.3089969, .26118) + (1.3960114,)*4 + (1.9198622, .6108652, .9424778)


def require(condition, rule, row=None):
    if not condition:
        where = '' if row is None else f'{row.trial} frame {row.frame}: '
        raise ValueError(where + rule)


def scale(x, a):
    return tuple(a*u for u in x)


def sub(x, y):
    return tuple(u-v for u, v in zip(x, y))


def norm(x):
    return math.hypot(*x)


def rotate(v, axis, angle):
    # Rodrigues rotation in the original (unreflected) model coordinates.
    x, y, z = v
    i, j, k = axis
    c, s = math.cos(angle), math.sin(angle)
    d = (1-c)*(i*x+j*y+k*z)
    return (c*x+s*(j*z-k*y)+d*i, c*y+s*(k*x-i*z)+d*j, c*z+s*(i*y-j*x)+d*k)


class Pads:
    """Independently locate the RH5DG2 pad centres from measured drive angles."""
    def __init__(self, path, fingers=('thumb', 'index', 'middle')):
        blob = path.read_bytes()
        self.digest = hashlib.sha256(blob).hexdigest()
        nodes = json.loads(blob)['nodes']
        self.chains = []
        for finger in fingers:
            idx = next((i for i, n in enumerate(nodes) if n['link'] == f'right_{finger}_force_sensor'), -1)
            require(idx >= 0, 'missing force sensor')
            chain = []
            while idx >= 0:
                n = nodes[idx]
                require(-1 <= n['parent'] < idx, 'invalid model hierarchy')
                chain.append(n)
                idx = n['parent']
            self.chains.append(chain)

    @lru_cache(maxsize=1024)
    def centres(self, drive):
        points = []
        for chain in self.chains:
            p = (0., .001, -.005)
            for node in chain:
                if node['drive'] >= 0:
                    angle = drive[node['drive']]*node['ratio']+node['offset']
                    p = rotate(p, node['axis'], angle)
                for axis, a in zip(((1,0,0),(0,1,0),(0,0,1)), node['rpy']):
                    if a:
                        p = rotate(p, axis, a)
                p = tuple(x+y for x, y in zip(p, node['xyz']))
            points.append(p)
        return tuple(points)


def rotation(a, b):
    """World rotation vector from a to b, shortest arc of b * conjugate(a)."""
    x, y, z, w = a
    u, v, s, t = b
    axis = (w*u-t*x-v*z+s*y, w*v-t*y-s*x+u*z, w*s-t*z-u*y+v*x)
    d = x*u+y*v+z*s+w*t
    length = norm(axis)
    if length < 1e-14:
        return ZERO
    return scale(axis, math.copysign(2*math.atan2(length, abs(d))/length, d))


def parse(raw):
    data = csv.DictReader(io.StringIO(raw.decode('utf-8-sig'), newline=''))
    header = data.fieldnames or []
    require(len(header) == len(set(header)) and set(header) == FIELDS, 'header')
    trials = {key: [] for key in TRIALS}
    for d in data:
        line = f'line {data.line_num}: '
        require(d['trial'] in trials, line+'unknown trial')
        require(None not in d and all(d.values()), line+'empty or extra field')
        require(all(d[k] in ('0', '1') for k in ('ground', 'peer', 'wall')), line+'boolean')
        try:
            values = {k: float(d[k]) for k in FIELDS - {'trial'}}
            flags = {k: int(d[k]) for k in ('frame', 'mask', 'ground', 'wall', 'peer')}
        except ValueError as exc:
            raise ValueError(line+'numeric field') from exc
        require(all(math.isfinite(x) for x in values.values()), line+'nonfinite')
        r = SimpleNamespace(trial=d['trial'], time=values['time'], pen=values['pen'], **flags)
        for key, axes in AXES.items():
            setattr(r, key, tuple(values[key+a] for a in axes))
        r.j = tuple(values['j'+str(j)] for j in range(13))
        rows = trials[r.trial]
        require(r.frame == len(rows) and abs(r.time-DT*r.frame) < 2e-6, 'sequence', r)
        require(abs(norm(r.wr)-1) < 2e-5 and abs(norm(r.q)-1) < 2e-5, 'quaternion norm', r)
        require(0 <= r.mask < 256 and 0 <= r.pen < .004, 'mask or penetration', r)
        require(all(lo-1e-6 <= q <= hi+1e-6 for lo, q, hi in zip(LO, r.j, HI)), 'joint limits', r)
        require(norm(r.w) <= 1e-6 and norm(rotation(IDENTITY, r.wr)) <= 1e-5, 'moving wrist', r)
        if not r.mask:
            require(norm(r.i) < 1e-7 and norm(r.t) < 1e-8, 'impulse without fingers', r)
        rows.append(r)
    for name, rows in trials.items():
        require(len(rows) == N, f'{name}: expected {N} frames')
    return trials


def consistency(rows):
    # Bound motion using the measured endpoint rates and their jump over the
    # frame. Impacts may occur at any substep. Refine the bound on smooth spans.
    for a, b in zip(rows, rows[1:]):
        dr = rotation(a.q, b.q)
        for delta, start, end, tol, what in (
                (sub(b.p, a.p), a.v, b.v, .00040, 'translation'),
                (dr, a.o, b.o, .012, 'rotation')):
            mid = tuple(.5*DT*(u+v) for u, v in zip(start, end))
            # A ball can hit the deck twice in 25 ms. Gravity then cancels part
            # of the normal impulse in the endpoint velocities. Bound Z separately
            # using the nonnegative support impulse and the actual floor height.
            if (what == 'translation' and b.trial == 'open' and b.ground
                    and not b.wall and not b.mask and b.frame >= 40):
                free = DT*start[2] - .5*G*DT*(DT+.001)
                impulse = end[2]-start[2]+G*DT
                require(impulse >= -1e-5 and free-1e-5 <= delta[2] <= free+DT*impulse+1e-5
                        and b.p[2] >= .004+RADIUS-.0015, 'deck integration', b)
                delta, mid, start, end = delta[:2], mid[:2], start[:2], end[:2]
            require(math.dist(delta, mid) <= .58*DT*math.dist(start, end)+tol, what+' integration', b)
        if b.trial not in HAND:
            require(not b.mask, 'hand force in free-body trial', b)
    return dict(frames=len(rows), max_penetration_mm=max(r.pen for r in rows)*1000,
                path_mm=1000*sum(math.dist(a.p, b.p) for a, b in zip(rows, rows[1:])),
                rotation_path_deg=math.degrees(sum(norm(rotation(a.q, b.q)) for a, b in zip(rows, rows[1:]))))


def hand(rows, pads):
    name = rows[0].trial
    start, end = rows[39], rows[119]
    work = rows[40:120]
    delta = sub(end.p, start.p)
    angle_vector = tuple(map(math.degrees, rotation(start.q, end.q)))
    distance = norm(delta)
    degrees = norm(angle_vector)
    excursions = [max(abs(start.j[k]-r.j[k]) for r in work) for k in range(13)]
    fingers = [max(excursions[k] for k in group) for group in ((10,11,12),(4,5,9),(2,3,8))]
    p_err = l_err = 0.
    for a, b in zip(rows, rows[1:]):
        require(not b.peer, 'unexpected second body', b)
        if name != 'open' or b.frame < 40:
            require(not b.wall, 'wall-assisted motion', b)
            require(not b.ground, 'table-assisted motion', b)
        # The opened body may subsequently collide with digits, rails and the
        # floor. The last two reactions do not enter the logged hand impulse.
        if b.ground or b.wall:
            continue
        # In free space the hand and gravity are the only external sources
        # of momentum. Sphere inertia is isotropic in the world frame.
        impulse = scale(sub(sub(b.v, a.v), (0., 0., -G*DT)), MASS)
        torque_impulse = scale(sub(b.o, a.o), INERTIA)
        dp, dl = math.dist(impulse, b.i), math.dist(torque_impulse, b.t)
        require(dp < 2e-6, 'linear momentum', b)
        require(dl < 2e-8, 'angular momentum', b)
        p_err, l_err = max(p_err, dp), max(l_err, dl)
    result = dict(net_mm=distance*1000, net_deg=degrees,
                  translation_xyz_mm=scale(delta, 1000), rotation_vector_deg=angle_vector,
                  max_finger_excursion_deg=list(map(math.degrees, fingers)),
                  max_impulse_error_Ns=p_err, max_angular_impulse_error_Nms=l_err)
    if name == 'open':
        require(max(fingers) > .01, 'no opening movement', end)
        fall = next((r for r in rows[40:] if r.ground), None)
        require(fall and start.p[2]-fall.p[2] > .015, 'no fall after opening', end)
        require(any(not r.mask and not r.ground and r.v[2] < -.1 for r in rows[40:fall.frame]),
                'no airborne release', end)
        return dict(result, landing_frame=fall.frame,
                    first_airborne_frame=next(r.frame for r in rows[40:] if not r.mask and not r.ground),
                    wall_frames=[r.frame for r in rows[40:] if r.wall])
    tripod = sum((r.mask & 7) == 7 for r in work)
    require(tripod >= 72 and all((r.mask & 7).bit_count() >= 2 for r in work),
            'insufficient finger contact', end)
    result['tripod_frames_of_80'] = tripod
    if name == 'still':
        drift = max(math.dist(r.p, start.p) for r in rows[40:])
        angle = max(math.degrees(norm(rotation(start.q, r.q))) for r in rows[40:])
        require(max(excursions) < .0001 and drift < .001 and angle < 3, 'static control drift', end)
        result.update(max_drift_mm=1000*drift, max_drift_deg=angle)
    else:
        require(sum(m > .005 for m in fingers) >= 2, 'insufficient finger motion', end)
        # The benchmark commands +Y translation and +Z rotation. Project on
        # those axes so an equal movement in the wrong direction cannot pass.
        if name == 'shift':
            require(delta[1] >= .004 and delta[1] >= .90*distance, 'translation along +Y', end)
        if name == 'turn':
            require(angle_vector[2] >= 15 and angle_vector[2] >= .90*degrees, 'rotation about +Z', end)
    if pads:
        gaps = []
        for r in work:
            for digit, point in enumerate(pads.centres(r.j)):
                if r.mask & (1 << digit):
                    gap = math.dist(point, r.p)-RADIUS-.006
                    # Impulse mask spans the interval; pad pose is the end sample.
                    require(-.003 <= gap <= .00025, 'pad FK/contact mismatch', r)
                    gaps.append(gap)
        result['fk_pad_gap_range_mm'] = [1000*min(gaps), 1000*max(gaps)]
    return result


def rolling(rows):
    # A point at the bottom of a sphere or level drum has velocity
    # v + omega x (0, 0, -R). Require sustained rolling, including displacement
    # and accumulated orientation, to exclude a stationary or sliding body.
    best, span = [], []
    for r in rows:
        speed = norm(r.v[:2])
        slip = math.hypot(r.v[0]-ROLL_RADIUS*r.o[1], r.v[1]+ROLL_RADIUS*r.o[0])
        # Only the world Z component of the local Y axis matters. The drum
        # is free to turn its axle in the horizontal plane.
        level = r.trial != 'drum' or abs(2*(r.q[1]*r.q[2]+r.q[3]*r.q[0])) < .01
        if (r.ground and not r.wall and not r.peer and level and abs(r.p[2]-.050) < .0005 and speed > .012 and
                abs(r.v[2]) < .01 and slip < .0005+.03*speed):
            span.append((r, slip))
            if len(span) > len(best):
                best = span
        else:
            span = []
    require(len(best) >= 8, 'no sustained rolling', rows[0])
    displacement, residual = 0., 0.
    for (a, _), (b, _) in zip(best, best[1:]):
        dr = rotation(a.q, b.q)
        delta = sub(b.p[:2], a.p[:2])
        displacement += norm(delta)
        residual += math.dist(delta, (ROLL_RADIUS*dr[1], -ROLL_RADIUS*dr[0]))
    require(displacement > .012 and residual < .05*displacement+.00025,
            'rolling displacement/angle mismatch', best[-1][0])
    return dict(roll_frames=[best[0][0].frame, best[-1][0].frame], roll_mm=1000*displacement,
                max_slip_mm_s=1000*max(v for _, v in best), roll_error_mm=1000*residual)


def rail_gap(p):
    """XY surface gap from either moving ball to the outer and inclined rails."""
    x, y = p[0]-.105, p[1]
    gap = min(.119-abs(x), .274-abs(y))
    for cx, cy, half, angle in ((.035, .165, .082, 23), (-.065, .159, .028, -34)):
        c, s = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        dx, dy = x-cx, y-cy
        u, v = abs(c*dx+s*dy)-half, abs(-s*dx+c*dy)-.007
        gap = min(gap, math.hypot(max(0., u), max(0., v))+min(0., max(u, v)))
    return gap-ROLL_RADIUS


def collisions(rows):
    if rows[0].trial == 'impact':
        hit = next((r for r in rows if r.peer), None)
        wall = next((r for r in rows if r.wall), None)
        require(hit and hit.frame > 0 and wall, 'missing ball or wall impact', rows[0])
        require(math.dist(hit.v, rows[hit.frame-1].v) > .01, 'no primary impulse at impact', hit)
        before = rows[hit.frame-1].b
        transfer = max(math.dist(before, r.b) for r in rows[hit.frame:])
        require(transfer > .005, 'no transfer to second ball', hit)
        require(hit.frame < wall.frame and abs(math.dist(hit.p, hit.b)-2*ROLL_RADIUS) < .004,
                'invalid ball contact geometry', hit)
        require(all(math.dist(r.b, before) <= .0005 for r in rows[:hit.frame]), 'premature ball motion', hit)
        for r in rows:
            gaps = (rail_gap(r.p), rail_gap(r.b), math.dist(r.p, r.b)-2*ROLL_RADIUS)
            require(min(gaps) > -.004, 'unreported overlap', r)
            if r.wall:
                require(min(gaps[:2]) < .004, 'invalid rail location', r)
        return dict(peer_hit=hit.frame, wall_hit=wall.frame, secondary_displacement_mm=transfer*1000)
    first = next((r for r in rows if r.ground), None)
    require(first and first.frame > 0 and rows[0].p[2]-first.p[2] > .005, 'no initial drop', rows[0])
    turn = max(math.degrees(norm(rotation(rows[0].q, r.q))) for r in rows)
    require(turn > 5, 'box did not rotate', first)
    require(all(r.ground and norm(r.v) < .005 and norm(r.o) < .1 for r in rows[-8:]),
            'box did not settle', rows[-1])
    # Project the three half-axes onto world Z. The lowest corner or face
    # must meet the deck at rest, independently of the contact flags.
    x, y, z, w = rows[-1].q
    extent = .024*abs(2*(x*z-w*y))+.017*abs(2*(y*z+w*x))+.014*abs(1-2*(x*x+y*y))
    require(abs(rows[-1].p[2]-extent-.032) < .00025, 'box support height', rows[-1])
    return dict(landing_frame=first.frame, peak_turn_deg=turn)


def audit(raw, pads=None):
    report = dict(status='FAIL', scope='RH5DG2 R4 offline simulation only',
                  sha256=hashlib.sha256(raw).hexdigest(),
                  pad_fk_model_sha256=pads.digest if pads else 'SKIPPED', trials={}, errors=[])
    try:
        trials = parse(raw)
        for name, rows in trials.items():
            try:
                summary = consistency(rows)
                if name in HAND:
                    for a, b in zip(trials['still'][:40], rows[:40]):
                        require(math.dist(a.p, b.p) < .00001 and norm(rotation(a.q, b.q)) < .0001
                                and math.dist(a.j, b.j) < .0001, 'unequal starting states', b)
                    summary.update(hand(rows, pads))
                elif name in ('roll', 'drum'):
                    summary.update(rolling(rows))
                else:
                    summary.update(collisions(rows))
                report['trials'][name] = summary
            except ValueError as exc:
                report['errors'].append(str(exc))
    except (ValueError, csv.Error, OverflowError) as exc:
        report['errors'].append(str(exc))
    if not report['errors']:
        report['status'] = 'PASS'
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('csv', type=Path)
    parser.add_argument('--out', type=Path)
    parser.add_argument('--model', type=Path, default=MODEL if MODEL.is_file() else None,
                        help='G2Model.json for the independent pad FK check (auto-detected in the project)')
    args = parser.parse_args()
    if args.out and args.out.resolve() in (args.csv.resolve(), args.model and args.model.resolve()):
        parser.error('Output must not overwrite an input')
    try:
        result = audit(args.csv.read_bytes(), Pads(args.model) if args.model else None)
        text = json.dumps(result, indent=2, allow_nan=False)
        if args.out:
            args.out.write_text(text + '\n', encoding='utf-8')
        print(text)
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
    raise SystemExit(0 if result['status'] == 'PASS' else 2)
