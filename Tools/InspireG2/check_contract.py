"""Recheck Unity JSONL positive/negative fixtures and 13-drive CSV exports offline."""
import argparse
import csv
import json
from pathlib import Path

from calibration_check import _single
from verify_record import inspect, require, validate

MODEL = Path(__file__).resolve().parents[2] / 'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json'


def records(path):
    with path.open(encoding='utf-8-sig') as stream:
        return [json.loads(line) for line in stream]


def check_csv(path, rows):
    """A frame's annotations belong on drive 1 exactly once and keep their order."""
    with path.open(encoding='utf-8-sig', newline='') as stream:
        fields = csv.DictReader(stream)
        count = 0
        for row in rows:
            s, x, y = row['input'], row['target'], row['feedback']
            for i in range(13):
                line = next(fields, None)
                require(line is not None and None not in line, 'missing or malformed CSV drive')
                require(int(line['drive']) == i+1 and int(line['frame']) == s['frame'] and
                        abs(float(line['time']) - s['time']) <= 1e-12 and
                        line['input'] == s['source'], 'CSV frame alignment')
                require(abs(float(line['feedback_time']) - y['stamp']) <= 1e-12, 'CSV feedback time')
                for q, key in ((x, 'target_rad'), (y, 'feedback_rad')):
                    if q['valid']:
                        require(_single(float(line[key])) == _single(q['q'][i]), 'CSV ' + key)
                    else:
                        require(line[key] == '', 'missing vectors must be blank')
                if i == 0:
                    events = json.loads(line['annotations_json'])
                    original = row.get('annotations') or []
                    require(len(events) == len(original), 'annotation count')
                    for e, expected in zip(events, original):
                        # JsonUtility may round source time on its second serialization.
                        require(abs(e['time'] - expected['time']) <= 1e-12 and
                                dict(e, time=expected['time']) == expected, 'event changed or reordered')
                    require(line['legacy_external'] == (row.get('external') or ''), 'legacy event loss')
                    require(json.loads(line['contacts_json']) == (y.get('contacts') or []), 'contact export')
                    count += len(events)
                else:
                    require(not any(line[k] for k in ('annotations_json', 'legacy_external', 'contacts_json')),
                            'repeated frame metadata')
        require(next(fields, None) is None, 'unexpected trailing CSV drives')
    return count


def check(folder, model_path=MODEL):
    model = json.loads(model_path.read_text(encoding='utf-8-sig'))
    valid = inspect(folder / 'ok.jsonl', model)
    rows = records(folder / 'ok.jsonl')
    require(valid.get('v2', 0) == 7, 'incomplete v2 recording')
    events = [e for row in rows for e in row['annotations']]
    require([e['kind'] for e in events] == ['select', 'confirm', 'open', 'close', 'rest'],
            'missing, duplicated or reordered event kinds')
    for i, e in enumerate(events):
        require(e['eventId'] == f'evt-{i}' and e['source'] == 'synthetic,offline' and
                e['trial'] == 'T-1' and e['clock'] == 'test_clock' and
                abs(e['time'] - (.249 + i*.025)) <= 1e-12, 'event provenance')
    n = check_csv(folder / 'ok.csv', rows)
    require(n == valid['annotations'] and n > 0, 'empty event fixture')
    # Strip only fields introduced in v2 to prove compatibility with v1
    # defaults. Do not count this as a new Unity recording.
    sample = next(r for r in rows if r['calibration']['version'] == 'bench-v1')
    old = json.loads(json.dumps(sample))
    old['version'] = 1
    for k in ('annotations', 'segment', 'boundary'):
        old.pop(k, None)
    for k in ('contacts', 'tripod', 'wrapContact'):
        old['feedback'].pop(k, None)
    for k in ('diameter', 'eccentricity', 'wrap', 'selfTest', 'request'):
        old['setup'].pop(k, None)
    for k in ('sampleSource', 'firstFrame', 'lastFrame', 'firstTime', 'lastTime',
              'angleSd', 'ratioSd', 'ratios'):
        old['calibration'].pop(k, None)
    validate(old, model)
    rejected = {}
    for f in sorted(folder.glob('bad-*.jsonl')):
        require(records(f), 'empty invalid fixture ' + f.name)
        try:
            inspect(f, model)
        except ValueError as error:
            rejected[f.name] = str(error)
        else:
            raise ValueError(f'unexpectedly accepted {f.name}')
    expected = {f'bad-{k}.jsonl' for k in ('bilateral', 'zone', 'contact', 'age', 'future',
                                          'angle', 'calibration', 'marker', 'level')}
    missing = expected.difference(rejected)
    require(not missing, f'missing negative fixtures: {sorted(missing)}')
    return dict(accepted=valid, legacy_projection=True, csv_annotations=n,
                rejected_count=len(rejected), rejected=rejected)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('contract', type=Path)
    parser.add_argument('--model', type=Path, default=MODEL)
    args = parser.parse_args()
    try:
        print(json.dumps(check(args.contract, args.model), indent=2))
    except (ValueError, OSError, KeyError, TypeError) as error:
        parser.error(str(error))
