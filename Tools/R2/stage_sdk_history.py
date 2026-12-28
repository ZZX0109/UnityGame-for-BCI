"""Verify both S02 source clocks before publishing a single immutable replay directory."""
import csv
import hashlib
import json
from pathlib import Path
import re
import sys
import tempfile

VERSION = "hs-replay/1"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def check(ok, reason):
    if not ok:
        raise ValueError(reason)


def prepare(base, n):
    proof = json.loads((base / 'reconcile.json').read_bytes())
    check(proof['status'] == 'PASS' and proof['speed'] == '1x'
          and proof['unity_matches'] == proof['export_matches'] == proof['decisions'] == 18,
          'Incomplete source-clock reconciliation')
    data = (base / 'export/PRED/PourMilk.csv').read_bytes()
    meta = json.loads((base / 'export/provenance.json').read_bytes())
    required = dict(subject='S02', session='MI', run=str(n), source='PRED', group='historical',
                    origin='public_historical_replay', value_kind='estimated', virtual_only=True,
                    side='right', trials=18, heartbeat_ms=100, display_hold_ms=2000,
                    build='b05-v1', model='tangent', sample_hz=512, reject_below=.60)
    check(all(meta.get(k) == v for k, v in required.items()), 'Wrong run/version/source')
    summary = (base / 'experiment/summary.json').read_bytes()
    predictions = (base / 'experiment/predictions.csv').read_bytes()
    report = json.loads(summary)
    check(sha(summary) == meta['summary_sha256'] and
          sha(predictions) == meta['predictions_sha256'] == report['predictions_sha256']
          and meta['source_sha256'] == report['sha256'][f'MI-{n}']
          and re.fullmatch('[0-9a-f]{64}', meta['source_sha256']), 'Source digest')
    rows = [r for r in csv.DictReader(predictions.decode('utf-8-sig').splitlines())
            if r['model'] == meta['model'] and int(r['run']) == n and r['group'] == 'historical']
    acks = [json.loads(s) for s in (base / 'unity.jsonl').read_bytes().splitlines()]
    # The upstream BCIMotorLab regression creates labeled synthetic doubles.
    # Never let a stripped or mixed label make those pass as real history.
    fixture = meta.get('test_only', False)
    check(type(fixture) is bool and meta['virtual_only'] is True
          and all(item.get('test_only', False) is fixture for item in (proof, report, *acks))
          and (fixture or not proof['session'].startswith('TEST_ONLY_')), 'Mixed provenance')
    decisions = meta['decisions']
    check(len(rows) == len(decisions) == len(acks) == len({r['trial'] for r in rows}) == 18, 'Decision count')
    events = {}
    previous_trial = 0
    for i, (row, d, ack) in enumerate(zip(rows, decisions, acks)):
        score = float(row['score'])
        command = 'REJECT' if score < .6 else row['prediction']
        sec = float(row['available_s'])
        delta = round(sec*1000) - round(float(rows[0]['available_s'])*1000)
        t = 1000 + (delta+99)//100*100
        trial = re.fullmatch(f'{n:03}-([0-9]{{3}})', row['trial'])
        check(trial and int(trial[1]) > previous_trial and sec > 0 and t <= 597000
              and row['prediction'] in ('OPEN', 'CLOSE', 'REST'), 'Invalid trial')
        previous_trial = int(trial[1])
        check(d['seq'] == i and row['trial'] == d['trial'] == ack['trial']
              and d['available_s'] == sec and sec*512 == ack['sample']
              and d['playback_ms'] == t and t > max(events, default=0)
              and d['command'] == ack['command'] == command and 0 <= score <= 1
              and abs(ack['score']-score) < 1e-6 and ack['session'] == proof['session']
              and ack['seq'] == i+1 and ack['accepted'] is True and ack['source'] == 'PRED'
              and ack['side'] == 'right' and ack['origin'] == 'historical', 'Stale receipt or decision')
        # Enrich newly staged bundles only after reconciliation. Old bundles remain readable.
        d.update(prediction=row["prediction"], score=score, has_score=True)
        events[t] = command
    check(proof['rejections'] == list(events.values()).count('REJECT'), 'Rejection count')
    times = range(0, 1000 + delta + 3001, 100)
    expected = ['R2_INTENT,0,PRED']
    action, since = 'REST', 0
    for i, t in enumerate(times):
        if t in events:
            action, since = events[t], t
        elif t-since >= 2000:
            action = 'REST'
        elif action == 'CLOSE':
            action = 'HOLD'
        expected.append(f'{i},{t},{action}')
    expected.append(f'{i+1},{t+100},STOP')
    check(t+100 <= 600000 and data.decode('ascii').splitlines() == expected, 'Timeline mismatch')
    meta.update(timeline_sha256=sha(data), schema=VERSION)
    return data, json.dumps(meta, indent=2, allow_nan=False).encode()


def verify(dest):
    manifest = json.loads((dest / 'manifest.json').read_bytes())
    check(manifest['schema'] == VERSION and len(manifest['runs']) == 2, 'Manifest')
    for n, entry in zip((9, 10), manifest['runs']):
        stem = f'R{n:02d}'
        data, meta = ((dest / (stem+ext)).read_bytes() for ext in ('.csv', '.json'))
        check(entry == dict(run=stem, csv=sha(data), metadata=sha(meta),
                            source=json.loads(meta)['source_sha256']), 'Readback mismatch')


def stage(root, dest):
    if dest.exists():
        raise FileExistsError(dest)
    prepared = {f'R{n:02d}': prepare(root/f'run{n}', n) for n in (9, 10)}
    check(len({json.loads(meta).get('test_only', False) for _, meta in prepared.values()}) == 1,
          'Mixed fixture and historical runs')
    dest.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent, prefix='.stage-') as tmp:
        path = Path(tmp) / 'bundle'
        path.mkdir()
        runs = []
        for name, (data, meta) in prepared.items():
            (path / (name+'.csv')).write_bytes(data)
            (path / (name+'.json')).write_bytes(meta)
            runs.append(dict(run=name, csv=sha(data), metadata=sha(meta),
                             source=json.loads(meta)['source_sha256']))
        (path/'manifest.json').write_bytes(json.dumps(dict(schema=VERSION, runs=runs)).encode())
        verify(path)
        path.rename(dest)


if __name__ == '__main__':
    stage(*map(Path, sys.argv[1:]))
