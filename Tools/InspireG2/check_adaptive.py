"""Independent R6 five-pad and 6-DoF transport audit (offline, 40 Hz).

python check_adaptive.py Results/InspireG2 --out adaptive-audit.json
Requires adaptive-0.jsonl through adaptive-4.jsonl from the same build.
"""
import argparse
import itertools
import json
import math
from pathlib import Path
from types import SimpleNamespace

from check_dexterity import DT, G, IDENTITY, MODEL, Pads, norm, require, rotation, scale, sub
from check_sequence import add, cross, degrees, transform
from verify_record import inspect

FINGERS = ('thumb', 'index', 'middle', 'ring', 'pinky')
PROFILES = ('cylinder', 'ellipse', 'rounded_box', 'waist', 'prism')
PHASES = 'rest approach close lift carry rotate restore lower release retreat'.split()


def vec(o, key, axes='xyz'):
    values = tuple(o[key][k] for k in axes)
    require(all(math.isfinite(v) for v in values), 'nonfinite ' + key)
    return values


def relative(q, ref):
    """World rotation q * conjugate(ref), identical up to whole quaternion sign."""
    x, y, z, w = ref
    u, v, s, t = q
    return (w*u-t*x-v*z+s*y, w*v-t*y-s*x+u*z, w*s-t*z-u*y+v*x, w*t+x*u+y*v+z*s)


def span(vectors):
    # A single diagonal sweep can change X/Y/Z and still span only one axis.
    a = max(vectors, key=norm)
    normal = max((cross(a, b) for b in vectors), key=norm)
    scale_n = norm(normal)
    if scale_n < 1e-10:
        return 0.
    return max(abs(sum(x*y for x, y in zip(v, normal))) for v in vectors) / scale_n


def profile_gap(center, profile, diameter):
    # Independent local cross section. Compare pad distance with the ideal side
    # surface at this longitudinal station. A small tolerance covers 48 facets
    # and the slope of the waisted piece. End planes and bore are not grasp sites.
    x, y, z = center
    if abs(y) > .046:
        return math.inf
    r = diameter/2
    if profile == 1:
        z /= .78
    elif profile == 2:
        return (abs(x)**6 + abs(z/.91)**6)**(1/6) - r - .006
    elif profile == 3:
        r *= .86 + .14*(y/.052)**2
    elif profile == 4:
        return max(abs(x),abs(z),(abs(x)+abs(z))/math.sqrt(2)) - r - .006
    return math.hypot(x,z) - r - .006


def frame(row, pads, n, profile):
    a, s, f, sample = (row[k] for k in ('setup', 'solid', 'feedback', 'input'))
    require(row['version'] == 6 and a['arena'] == 11 and a['profile'] == profile,
            'wrong trial/version')
    require(sample['frame'] == n and abs(sample['time']-DT*n) < .00001 and
            not row['boundary'] and f['valid'] and row['target']['valid'], 'interrupted trial')
    w = vec(s, 'wrist')
    wr = vec(s, 'wristQ', 'xyzw')
    measured = tuple(f['q'])
    positions = [add(w, transform(wr, local)) for local in pads.centres(measured)]
    bits = s['padMask']
    require(type(bits) is int and 0 <= bits <= 31 and bits & s['mask'] == bits, 'pad mask')
    fk_error = 0.
    simultaneous = bits == 31 and not s['ground']
    normals = []
    p, q = vec(s['item'], 'p'), vec(s['item'], 'q', 'xyzw')
    inverse = (*scale(q[:3],-1), q[3])
    gap_error = 0.
    for i, centre in enumerate(positions):
        contact = f['contacts'][i]
        require(contact['finger'] == i and abs(contact['radius']-.006) < 1e-7, 'wrong finger')
        fk_error = max(fk_error, math.dist(centre, vec(contact, 'center')))
        normals.append(vec(contact, 'normal'))
        if bits & (1 << i) and contact['valid']:
            gap = profile_gap(transform(inverse,sub(centre,p)), profile, a['diameter'])
            gap_error = max(gap_error,abs(gap-contact['gap']))
        # Forces integrate over the previous tick. Count a five-pad frame
        # only if the endpoint geometry also supports all five impulses.
        if not (contact['valid'] and abs(norm(normals[-1])-1) < .0001 and
                -.003 < contact['gap'] < .00015 and s['loads'][i] > 1e-5):
            simultaneous = False
    require(fk_error < .00001, 'pad FK disagrees with feedback centre')
    if simultaneous:
        require(gap_error < .00020, 'pad distance disagrees with independent profile')
        require(all(sum(x*y for x, y in zip(normals[0], normal)) < -.45
                    for normal in normals[1:]), 'thumb not opposed')
    offset = add((.102240117,-.003236759,.163953307),
                 scale((-.367453,0,.930042), a['diameter']*.5*(.86 if profile==3 else 1)-.022))
    return SimpleNamespace(center=add(w,transform(wr,offset)),trial=PROFILES[profile], frame=n, phase=a['request'],
                           w=w, wr=wr, goal=vec(a, 'handGoal'), target=vec(a, 'attitude', 'xyzw'),
                           p=p, q=q, gap_error=gap_error, v=vec(s, 'v'),
                           omega=vec(s, 'omega'), impulse=vec(s, 'impulse'), mask=s['mask'],
                           pads=bits, ground=s['ground'], all_five=simultaneous, j=measured,
                           fk_error=fk_error, sweeps=s['sweepQueries'], hits=s['meshContacts'])


def audit(path, model, pads, profile):
    summary = inspect(path, model)
    with path.open(encoding='utf-8-sig') as f:
        raw = [json.loads(line) for line in f]
    start = raw[0]['setup']
    require(all((x['session'], x['segment'], x['code']) ==
                (raw[0]['session'], raw[0]['segment'], raw[0]['code']) and
                x['setup']['diameter'] == start['diameter'] and x['setup']['mass'] == start['mass']
                for x in raw), 'session or body changed')
    rows = [frame(x, pads, n, profile) for n, x in enumerate(raw)]
    parts = [(k, list(g)) for k, g in itertools.groupby(rows, lambda r: r.phase)]
    require([k for k, _ in parts] == PHASES, 'missing or reordered phases')
    rest, approach, close, lift, carry, turn, restore, lower, release, retreat = [g for k, g in parts]
    require(all(r.ground and not r.mask for r in rest + approach) and close[-1].pads == 31,
            'no independent tabletop pickup')
    held = lift[-1:] + carry + turn + restore
    require(all(not r.ground and r.pads & 1 and r.pads & 30 and r.hits > 0 for r in held),
            'lost airborne opposition or mesh contact')
    five = sum(r.all_five for r in held)
    run = max((len(list(g)) for active, g in itertools.groupby(held, lambda r: r.all_five)
               if active), default=0)
    require(run >= 8 and five >= .75*len(held) and
            sum(r.all_five for r in turn) >= .75*len(turn), 'no sustained simultaneous five-pad load')
    rise = lift[-1].p[2]-rest[0].p[2]
    travel = math.dist(lift[-1].p[:2], carry[-1].p[:2])
    require(rise > .060 and travel > .070, 'insufficient transport')
    require(lower[-1].ground and lower[-1].mask, 'not a supported placement')
    clear = release[-8:] + retreat
    require(all(not r.mask and r.ground for r in clear), 'release incomplete')
    withdrawal = math.dist(retreat[-1].w, clear[0].w)
    require(withdrawal > .04 and max(math.dist(r.p, clear[0].p) for r in clear) < .004,
            'payload follows departing hand')
    max_impulse = 0.
    for a, b in zip(rows, rows[1:]):
        require(math.dist(a.p,b.p) < .012 and degrees(a.q,b.q) < 12 and
                math.dist(a.w,b.w) < .03 and degrees(a.wr,b.wr) < 8, 'teleport', b)
        if not b.ground:
            error = math.dist(scale(sub(sub(b.v, a.v), (0, 0, -G*DT)), start['mass']), b.impulse)
            require(error < 2e-6, 'linear impulse error', b)
            max_impulse = max(max_impulse, error)
            for delta, prev, cur, tol in ((sub(b.p,a.p), a.v, b.v, .0004),
                                          (rotation(a.q,b.q), a.omega, b.omega, .012)):
                require(math.dist(delta,scale(add(prev,cur),DT*.5)) <=
                        .58*DT*math.dist(prev,cur) + tol, 'pose/velocity disagreement', b)
    tr = [sub(r.w, close[-1].w) for r in lift + carry]
    goals = [sub(r.goal, close[-1].goal) for r in lift + carry]
    require(min(span(tr), span(goals)) > .005, 'translation test lacks independent XYZ')
    origin = carry[-1]
    rotations = [relative(r.wr,origin.wr) for r in turn]
    vectors = [scale(rotation(IDENTITY, q),180/math.pi) for q in rotations]
    commanded = [scale(rotation(origin.target,r.target),180/math.pi) for r in turn]
    peaks = [max(map(abs,axis)) for axis in zip(*vectors)]
    require(min(peaks) >= 18 and min(span(vectors),span(commanded)) > 8, 'rotation test lacks independent XYZ')
    # At each change of target the actuator starts a new slew. Compare the
    # best observed response to each axis's largest requested orientation.
    errors = []
    for k in range(3):
        i = max(range(len(turn)), key=lambda i: abs(commanded[i][k]))
        target = turn[i].target
        errors.append(min(degrees(relative(target,origin.target), q)
                          for r,q in zip(turn,rotations) if degrees(r.target,target) < .1))
    misses = [math.dist(list(g)[-1].center, goal)
              for goal,g in itertools.groupby(lift+carry,lambda r:r.goal)]
    require(max(misses) < .001, 'grab centre missed target')
    require(max(errors) < 3 and degrees(restore[-1].wr,origin.wr) < 3, 'wrist tracking error')
    lag = max(degrees(q,relative(r.q,origin.q)) for r,q in zip(turn,rotations))
    center_lag = max(math.dist(r.p,r.center) for r in held)
    require(lag < 5 and center_lag < .003, 'object pose detached from wrist')
    checks = sum(r.sweeps for r in rows)
    require(checks > 0 and summary['peak_penetration_mm'] < 3, 'no sweep or excess penetration')
    return dict(file=summary['file'], sha256=summary['sha256'], frames=len(rows), code=raw[0]['code'],
                initial_heading_deg=start['heading'], diameter_mm=start['diameter']*1000,
                lift_mm=rise*1000, carry_mm=travel*1000,
                held_frames=len(held), simultaneous_frames=five, max_simultaneous_run=run,
                rotation_frames=len(turn), simultaneous_rotation_frames=sum(r.all_five for r in turn),
                center_lag_mm=center_lag*1000,
                rotation_xyz_peak_deg=peaks, wrist_error_deg=errors, object_lag_deg=lag,
                xyz_independent_span_mm=span(tr)*1000, goal_error_mm=max(misses)*1000,
                peak_penetration_mm=summary['peak_penetration_mm'],
                profile_error_mm=max(r.gap_error for r in held if r.all_five)*1000,
                fk_error_mm=max(r.fk_error for r in rows)*1000, linear_impulse_error_Ns=max_impulse,
                withdrawal_mm=withdrawal*1000, sweep_queries=checks, mesh_hits=sum(r.hits for r in rows),
                closed_angles_rad=close[-1].j)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory',type=Path)
    parser.add_argument('--model',type=Path,default=MODEL)
    parser.add_argument('--out',type=Path)
    args = parser.parse_args()
    report = dict(status='FAIL',trials={},errors=[])
    try:
        pads = Pads(args.model,FINGERS)
        report['model_sha256'] = pads.digest
        for i,name in enumerate(PROFILES):
            try:
                report['trials'][name] = audit(args.directory/f'adaptive-{i}.jsonl',args.model,pads,i)
            except (OSError,KeyError,TypeError,AttributeError,IndexError,ValueError,OverflowError) as exc:
                report['errors'].append(f'{name}: {exc}')
        trials = list(report['trials'].values())
        if not report['errors']:
            require(len({t['code'] for t in trials}) == 1, 'mixed builds')
            require(max(math.dist(a['closed_angles_rad'],b['closed_angles_rad'])
                        for a,b in itertools.combinations(trials,2)) > .03,
                    'identical hand closure across profiles')
            report['status'] = 'PASS'
    except (OSError, KeyError, ValueError) as exc:
        report['errors'].append(str(exc))
    text = json.dumps(report,indent=2,allow_nan=False)
    if args.out:
        args.out.write_text(text+'\n',encoding='utf-8')
    print(text)
    return int(report['status'] != 'PASS')


if __name__ == '__main__':
    raise SystemExit(main())
