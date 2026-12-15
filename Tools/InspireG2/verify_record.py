"""Check session JSONL against Recording.Validate. Read only, no motor commands."""
import argparse
from collections import Counter
import hashlib
import json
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


def validate(row, model, prev=-1):
    """Raise ValueError for one inconsistent Unity session row, else return its time."""
    version = _integer(row, 'version')
    require(version in (1, 2), 'schema version')
    s, x, y, a = (row[k] for k in ('input', 'target', 'feedback', 'setup'))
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
    if version == 2:
        require(0 < _single(a['diameter']) <= .5, 'diameter')
        _single(a['eccentricity'])
        size = 38 if a['fixture'] == 4 and _flag(a, 'wrap') else 8
        require(isinstance(y['contacts'], list) and len(y['contacts']) == size,
                f'need {size} contact samples')
        for contact in y['contacts']:
            _contact(contact, online)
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
    counts = Counter()
    digest = hashlib.sha256()
    with path.open('rb') as records:
        for n, raw in enumerate(records, 1):
            digest.update(raw)
            try:
                row = json.loads(raw.decode('utf-8-sig' if n == 1 else 'utf-8'))
                previous = validate(row, model, previous)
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
