"""Check session JSONL against Recording.Validate. Read only, no motor commands."""
import argparse
from collections import Counter
import hashlib
import json
import math
from pathlib import Path

from calibration_check import _number, _single, validate as validate_profile


def require(condition, reason):
    # Unlike assert, these checks must also run under python -O.
    if not condition:
        raise ValueError(reason)


def _flag(obj, key):
    value = obj.get(key, False)
    require(type(value) is bool, key + ' must be boolean')
    return value


def _integer(obj, key):
    n = obj[key]
    require(type(n) is int and -2147483648 <= n <= 2147483647, key + ' must be int32')
    return n


def _vector(channel, model, key):
    q = channel.get('q')
    if not _flag(channel, 'valid'):
        require(q is None or q == [], key + ' invalid yet has angles')
        return
    require(isinstance(q, list) and len(q) == 13, key + ' needs 13 angles')
    for i, v in enumerate(q):
        require(_single(model['lo'][i]) <= _single(v) <= _single(model['hi'][i]),
                f'{key} drive {i + 1} outside limits')


def _zone(z, online):
    level = _single(z['level'])
    seconds = _single(z['seconds'])
    fields = ('normal', 'shear', 'direction', 'proximity')
    present = [k for k in fields if _flag(z, 'has' + k.title())]
    if not _flag(z, 'valid'):
        require(z['state'] == 'missing' and level == seconds == 0 and not present,
                'missing zone carries a value or state')
        return False
    require(online and 0 <= level <= 1, 'live zone on missing feedback or invalid level')
    for key in present:
        _single(z[key])
    if level > 0:
        require(z['state'] in ('start', 'hold') and seconds > 0, 'invalid contact')
        return True
    require(z['state'] in ('idle', 'release') and seconds == 0, 'invalid non-contact')
    return False


def _annotation(e):
    require(_number(e['time']) >= 0 and
            e['kind'] in ('select', 'confirm', 'open', 'close', 'rest'), 'invalid event')
    for k in ('eventId', 'source', 'clock', 'trial'):
        require(isinstance(e[k], str) and e[k].strip(), 'missing event ' + k)


def _contact(c, online):
    valid, touching = _flag(c, 'valid'), _flag(c, 'touching')
    require((not valid or online) and (not touching or valid), 'invalid contact flags')
    require(_single(c['radius']) > 0, 'contact radius')
    for name in ('center', 'point', 'normal'):
        for axis in 'xyz':
            _single(c[name][axis])
    for name in ('facing', 'candidateGap', 'gap', 'compression'):
        _single(c[name])


def _point3(obj, key):
    v = obj[key]
    require(isinstance(v, dict), key + ' needs a Vector3')
    return tuple(_single(v[k]) for k in 'xyz')


def _motion(row):
    """Check independently recorded table clearance, grip and terminal events."""
    setup, feedback, m = row['setup'], row['feedback'], row['motion']
    require(isinstance(m, dict), 'missing motion snapshot')
    require(not _flag(setup, 'selfTest') and setup['fixture'] in (1, 4) and
            _flag(setup, 'wrap') == (setup['fixture'] == 4),
            'use movable foam or a wrapped cylinder')
    require(_single(.01) <= _single(setup['mass']) <= 1 and
            0 <= _single(setup['friction']) <= 1.5, 'mass or friction outside range')
    x, y, z = _point3(setup, 'handGoal')
    require(abs(x) <= _single(.08) and abs(y) <= _single(.18) and 0 <= z <= _single(.16),
            'hand goal outside travel')
    _point3(m, 'hand')
    _point3(m, 'velocity')
    height = _point3(m, 'position')[2]
    require(height >= 0, 'object below table')
    for k in ('grip', 'slipping', 'supported', 'released', 'dropped'):
        require(type(m[k]) is bool, 'motion.' + k + ' must be boolean')
    require(feedback['supported'] is m['supported'] and m['supported'] == (height <= _single(1e-6)),
            'support flag disagrees with table clearance')
    require(_single(m['limitN']) >= 0 and _single(m['slip']) >= 0, 'negative force limit or slip')
    load = _single(m['normalN'])
    require(0 <= load <= _single(5.0001) and
            abs(load*_single(setup['friction']) - _single(m['limitN'])) < 1e-5 and
            (not m['grip'] or load > 0), 'inconsistent simulated load')
    count = _integer(m, 'contacts')
    require(0 <= count <= 38, 'contact count outside range')
    require(not m['grip'] or (_flag(row['target'], 'valid') and _flag(feedback, 'valid') and count >= 2),
            'grip without valid input, feedback and two contacts')
    # A slide may reach the drop threshold in the very same simulation step.
    require(sum(m[k] for k in ('grip', 'released', 'dropped')) <= 1, 'conflicting grip events')


_ARENAS = {1: 'palm', 2: 'roll', 3: 'drum', 4: 'impact', 5: 'box',
           6: 'palm_drum', 7: 'palm_box', 8: 'transfer', 9: 'spool', 10: 'bead', 11: 'adaptive'}
_HAND_ARENAS = (1, 6, 7, 8, 9, 10, 11)
_TRANSFER = (8, 9, 10)
# FingerWalk's frozen RH5DG2 basis. Inverse LookRotation of the negative
# thumb/index/middle plane normal and its in-plane Y axis at Neutral().
_WRIST = (-.8222624, -.03779219, .567652047, .0150808226)
_CENTRE = (.102067308, .021104765, .164235055)


def _quaternion(obj, key):
    q = obj[key]
    require(isinstance(q, dict), key + ' needs a Quaternion')
    values = tuple(_single(q[k]) for k in 'xyzw')
    require(abs(sum(v*v for v in values) - 1) < .0001, key + ' not unit length')
    return values


def _pose(body, shape):
    require(_integer(body, 'shape') == shape, 'wrong solid shape')
    p, half = _point3(body, 'p'), _point3(body, 'half')
    require(sum(v*v for v in p) < 100, 'solid position out of bounds')
    require(min(half) > 0 and sum(v*v for v in half) < _single(.2)**2,
            'invalid solid half extents')
    _quaternion(body, 'q')


def _workspace(v, eps=0):
    return (abs(v[0]) <= _single(.121)+eps and abs(v[1]) <= _single(.205)+eps
            and _single(.010)-eps <= v[2] <= _single(.19)+eps)


def _transfer(a, s, mode, q):
    # handGoal is a target for the manipulation centre in world space. The
    # logged wrist is the base transform of the rig, not that centre.
    sx, sy, sz = _point3(a, 'spawn')
    require(abs(sx) <= _single(.07) and abs(sy) <= _single(.12) and sz == 0,
            'spawn outside table')
    require(_workspace(_point3(a, 'handGoal')), 'hand goal outside workspace')
    require(min(math.dist(q, _WRIST), math.dist(q, tuple(-x for x in _WRIST))) < 1e-5,
            'unexpected wrist orientation')
    x, y, z, w = q
    u, v, t = _CENTRE
    i, j, k = y*t-z*v+w*u, z*u-x*t+w*v, x*v-y*u+w*t
    rot = (u+2*(y*k-z*j), v+2*(z*i-x*k), t+2*(x*j-y*i))
    centre = tuple(p+d for p, d in zip(_point3(s, 'wrist'), rot))
    require(_workspace(centre, 2e-7), 'actual centre outside workspace')
    checks, contacts = _integer(s, 'triangleChecks'), _integer(s, 'meshContacts')
    require(0 <= contacts <= checks, 'invalid triangle counters')
    if mode == 8:
        require(checks == contacts == 0, 'triangle counts on analytical ball')
    else:
        require(not s['mask'] or contacts > 0, 'mesh load without mesh contact')
    expected = (.01875,)*3 if mode == 8 else (.022, .022, .016) if mode == 9 else (.01875, .01875, .0183)
    require(math.dist(_point3(s['item'], 'half'), expected) < 1e-7,
            'wrong transfer body dimensions')


def _solid(row, model):
    """Validate a v4, v5 or v6 snapshot, not a physical performance claim."""
    a, s, f, inp = (row[k] for k in ('setup', 'solid', 'feedback', 'input'))
    mode = _integer(a, 'arena')
    hand = mode in _HAND_ARENAS
    require(isinstance(s, dict) and mode in _ARENAS, 'missing solid or unknown arena')
    require((mode == 11) == (row['version'] in (6, 7)) and (mode in _TRANSFER) == (row['version'] == 5), 'arena and schema mismatch')
    require(a['fixture'] == 0 and not _flag(a, 'selfTest') and not _flag(a, 'wrap'),
            'solid requires no fixture')
    launch, spin = _single(a['launch']), _single(a['spin'])
    require(_single(.01) <= _single(a['mass']) <= _single(.15) and
            0 <= _single(a['friction']) <= 1.5 and
            0 <= launch <= _single(.8) and abs(spin) <= 25 and
            (not hand or launch == spin == 0), 'invalid rigid setup or palm launch')
    require(inp['source'] == 'MANUAL', 'solid requires manual simulation input')
    _vector({'valid': True, 'q': inp['manual']}, model, 'manual')
    _pose(s['item'], 3 if mode in (9, 10, 11) else 2 if mode in (3, 6) else 1 if mode in (5, 7) else 0)
    for key in ('v', 'omega', 'impulse', 'twist'):
        _point3(s, key)
    require(0 <= _single(s['pen']) < _single(.1), 'invalid penetration')
    wrist = _quaternion(s, 'wristQ')
    if mode == 11:
        k = _integer(a, 'profile')
        r = _single(a['diameter'])*.5
        require(0 <= k <= 4 and _single(.016) <= r <= _single(.025), 'invalid profile')
        sx, sy, sz = _point3(a, 'spawn')
        require(abs(sx) <= _single(.07) and abs(sy) <= _single(.12) and sz == 0 and
                abs(_single(a['heading'])) <= 180 and (math.hypot(*_point3(a,'handGoal')) < 3 if row['version']==7 else _workspace(_point3(a,'handGoal'))), 'invalid work area')
        _quaternion(a, 'attitude')
        half = (r, .052, r*(.78 if k == 1 else .91 if k == 2 else 1))
        require(math.dist(half, _point3(s['item'], 'half')) < 1e-7, 'unexpected handle dimensions')
        _flag(a, 'aboutWrist')
        require(math.hypot(*_point3(a, 'wristGoal')) < (3 if row['version']==7 else .6), 'invalid wrist reference')
        hits = _integer(s, 'meshImpacts')
        pairs = _integer(s, 'meshPairs')
        stops = _integer(s, 'conservativeStops')
        impulse = _point3(s, 'gateImpulse')
        normal = _point3(s, 'firstNormal')
        _point3(s, 'firstPoint')
        require(0 <= _single(s['impactFraction']) <= 1 and min(hits, pairs, stops) >= 0 and
                s['wall'] == (hits > 0) and (not hits or abs(math.hypot(*normal)-1) < .0001) and
                (_flag(a, 'barrier') or not (hits or pairs or stops or any(impulse))), 'invalid gate event')
        pad = _integer(s, 'padMask')
        require(0 <= pad < 32 and pad & ~s['mask'] == 0, 'invalid individual pad mask')
        require(0 <= _integer(s, 'sweepHits') <= _integer(s, 'sweepQueries') and
                0 <= _integer(s, 'meshContacts') <= _integer(s, 'triangleChecks') and
                (not s['mask'] or s['meshContacts']), 'invalid contact counters')
    elif mode in _TRANSFER:
        _transfer(a, s, mode, wrist)
    else:
        require(not any(_point3(a, 'handGoal')), 'v4 requires a stationary wrist')
        require(not any(_point3(s, 'wrist')) and not any(wrist[:3]) and abs(wrist[3]) == 1,
                'wrist moved')
    for key in ('ground', 'wall', 'peer'):
        require(type(s[key]) is bool, 'solid.' + key + ' must be boolean')
    require(f['supported'] is s['ground'], 'solid support disagrees with feedback')
    # Other arenas serialize an unused default struct with a zero quaternion.
    if mode == 4:
        _pose(s['other'], 0)
        _point3(s, 'otherV')
        _point3(s, 'otherOmega')
    else:
        require(not s['peer'], 'peer collision outside impact arena')
    require(isinstance(s['loads'], list) and len(s['loads']) == 8, 'need 8 load channels')
    mask = 0
    for i, raw in enumerate(s['loads']):
        load = _single(raw)
        require(load >= 0, 'negative contact impulse')
        if load > 0:
            mask |= 1 << i
    require(_integer(s, 'mask') == mask and (mask == 0 or (hand and _flag(f, 'valid'))),
            'contact mask inconsistent with loads, arena or feedback')


def validate(row, model, prev=-1):
    """Raise ValueError for one inconsistent Unity session row, else return its time."""
    version = _integer(row, 'version')
    require(version in (1, 2, 3, 4, 5, 6, 7), 'schema version')
    s, x, y, a = (row[k] for k in ('input', 'target', 'feedback', 'setup'))
    require(_flag(a, 'movable') == (version == 3), 'movable setup requires schema v3')
    require(_flag(a, 'arm') == (version == 7), 'arm command version')
    if version == 7:
        state = row['solid']['arm']
        require(0 <= _integer(a, 'armLocks') <= 127 and _integer(a, 'armEpoch') >= 0, 'arm options')
        for array in [a['armQ'], state['actual'], state['desired'], state['velocity']]:
            require(len(array) == 7 and all(math.isfinite(_single(v)) for v in array), 'arm vector')
        _point3(state, 'goal')
        _point3(state, 'closest')
        _quaternion(state, 'rotation')
        require(state['digest'] == '42689a4899a5c79bac1840b841f630d3e955dcfc2cc0102068910915cd7e4112',
                'wrong arm asset')
    if version < 4 and 'arena' in a:
        require(_integer(a, 'arena') == 0, 'solid arena requires schema v4 or v5')
    t = _number(s['time'])
    require(t >= 0 and t > prev, 'input clock order')
    require(isinstance(s['source'], str) and s['source'], 'missing input source')
    require(validate_profile(row['calibration'], s['source']), 'invalid calibration or source')
    _vector(x, model, 'target')
    _vector(y, model, 'feedback')
    online = _flag(y, 'valid')
    stamp = _number(y['stamp'])
    if online:
        require(0 <= stamp <= t + .0001 and t - stamp <= .150000001, 'feedback age')
    else:
        require(not any(_flag(y, k) for k in ('arrived', 'bilateral', 'tripod', 'wrapContact')),
                'missing feedback carries a result')
    require(isinstance(y['zones'], list) and len(y['zones']) == 8, 'need 8 zones')
    active = [_zone(z, online) for z in y['zones']]
    require(not _flag(y, 'bilateral') or all(active[:2]), 'bilateral without two zones')
    require(not _flag(y, 'tripod') or _flag(y, 'bilateral') and all(active[:3]),
            'tripod without bilateral and three zones')
    require(0 < _single(a['thickness']) <= .5 and 0 <= _single(a['delay']) <= 2 and
            0 <= _single(a['rate']) <= 20 and 0 <= _single(a['baseline']) <= 1 and
            0 <= _integer(a, 'fixture') < 6 and 0 <= _integer(a, 'probe') < 8 and
            _integer(a, 'dropEvery') >= 0, 'fixture')
    if version >= 2:
        require(0 < _single(a['diameter']) <= .5, 'diameter')
        _single(a['eccentricity'])
        size = 38 if a['fixture'] == 4 and _flag(a, 'wrap') else 8
        require(isinstance(y['contacts'], list) and len(y['contacts']) == size,
                f'need {size} contact samples')
        for contact in y['contacts']:
            _contact(contact, online)
    if version == 3:
        _motion(row)
    if version >= 4:
        _solid(row, model)
    events = row.get('annotations')
    if events is not None:
        require(isinstance(events, list), 'annotations array')
        for e in events:
            _annotation(e)
    return t


def inspect(path, model):
    path = Path(path)
    if not isinstance(model, dict):
        model = json.loads(Path(model).read_text(encoding='utf-8-sig'))
    require(len(model['lo']) == len(model['hi']) == 13, 'model dimensions')
    previous = -1
    transfer_id = last_wrist = None
    counts = Counter()
    digest = hashlib.sha256()
    with path.open('rb') as records:
        for n, raw in enumerate(records, 1):
            digest.update(raw)
            try:
                row = json.loads(raw.decode('utf-8-sig' if n == 1 else 'utf-8'))
                timestamp = validate(row, model, previous)
                if row['version'] in (5, 6, 7):
                    a, solid = row['setup'], row['solid']
                    require(_integer(row['input'], 'frame') == n-1, 'v5/v6 frame discontinuity')
                    identity = (a['arena'], _point3(a, 'spawn'), _single(a['mass']), row.get('session'))
                    adaptive = row['version'] in (6, 7)
                    if adaptive:
                        identity += (a['profile'], a['diameter'], a['heading'], a['barrier'], row['version'])
                    wrist = _point3(solid, 'wrist')
                    if n == 1:
                        transfer_id = identity
                        pos = _point3(solid['item'], 'p')
                        start = (*identity[1][:2], .016 if a['arena'] == 9 else .0183 if a['arena'] == 10 else .01875)
                        if adaptive:
                            start = (*identity[1][:2], solid['item']['half']['z'])
                        require(timestamp <= 1e-7 and math.dist(pos, start) <= .0001,
                                'invalid v5/v6 sequence origin')
                        initial_height = pos[2]
                        counts['wrist_travel_mm'] = 0.
                    else:
                        require(identity == transfer_id, 'v5/v6 session or body changed')
                        step = math.dist(wrist, last_wrist)
                        # R5 handling records advance in 25 ms ticks at most 4 mm per tick.
                        if row['version'] == 7:
                            frame = solid['arm']
                            require(abs(timestamp-previous-.025) <= 1e-6 or
                                    .15 < timestamp-previous <= 10 and frame['stop']=='input gap', 'arm clock')
                            for p, q, speed in zip(last_arm, frame['actual'], frame['velocity']):
                                require(abs(speed) <= 2.80001 and abs(q-p-speed*.025)<2e-6, 'arm continuity')
                        else:
                            require(abs(timestamp-previous-.025) <= 1e-6, 'v5/v6 time discontinuity')
                            if adaptive:
                                cosine = abs(sum(u*v for u,v in zip(prev_q, _quaternion(solid, 'wristQ'))))
                                require(cosine > math.cos(math.radians(.83)), 'angular step')
                            require(step <= (.011 if adaptive else .0041), 'wrist speed or reset')
                        counts['wrist_travel_mm'] += step*1000
                    if row['version'] == 7:
                        last_arm = solid['arm']['actual']
                    last_wrist = wrist
                    prev_q = _quaternion(solid, 'wristQ')
                    counts['peak_center_rise_mm'] = max(counts['peak_center_rise_mm'],
                                                        (solid['item']['p']['z']-initial_height)*1000)
                    counts['triangle_checks'] += solid['triangleChecks']
                    counts['mesh_contacts'] += solid['meshContacts']
                    counts['mesh_contact_frames'] += int(solid['meshContacts'] > 0)
                else:
                    require(transfer_id is None, 'v5/v6 recording changed schema')
                previous = timestamp
            except (KeyError, TypeError, AttributeError, ValueError, OverflowError) as exc:
                raise ValueError(f'{path.name}:{n}: {exc}') from exc
            counts['frames'] += 1
            counts['source_' + row['input']['source']] += 1
            counts['v' + str(row['version'])] += 1
            for key in ('target', 'feedback'):
                if not row[key].get('valid'):
                    counts['invalid_' + key] += 1
            for z in row['feedback']['zones']:
                counts[z['state']] += 1
            for key in ('bilateral', 'tripod', 'wrapContact'):
                if row['feedback'].get(key):
                    counts[key + '_frames'] += 1
            if row['version'] == 3:
                for key in ('grip', 'slipping', 'supported', 'released', 'dropped'):
                    counts[key + '_frames'] += int(row['motion'][key])
            if row['version'] >= 4:
                solid = row['solid']
                counts['arena_' + _ARENAS[row['setup']['arena']]] += 1
                counts['hand_load_frames'] += int(solid['mask'] != 0)
                for key in ('ground', 'wall', 'peer'):
                    counts[key + '_frames'] += int(solid[key])
                counts['peak_penetration_mm'] = max(counts['peak_penetration_mm'],
                                                    _single(solid['pen']) * 1000)
            counts['annotations'] += len(row.get('annotations') or [])
    require(counts['frames'] > 0, f'{path.name}: empty')
    return dict(file=path.name, sha256=digest.hexdigest(), **counts)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('model', type=Path)
    parser.add_argument('recordings', type=Path, nargs='+')
    args = parser.parse_args()
    try:
        print(json.dumps([inspect(f, args.model) for f in args.recordings], indent=2))
    except (OSError, ValueError) as error:
        parser.error(str(error))
