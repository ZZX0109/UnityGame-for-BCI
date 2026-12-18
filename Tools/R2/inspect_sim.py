"""Aggregate R2 simulation exports. A batch test is not an operator trial."""
import json
import sys
from pathlib import Path
from audit_task import audit


def inspect(path):
    with path.open(encoding='utf-8-sig') as stream:
        rows = [json.loads(line) for line in stream if line.strip()]
    if not rows:
        return None
    trials = audit(rows)['trials']
    if len(trials) != 1 or trials[0]['source'] != 'Unity/batch-simulation':
        raise ValueError(f'expected one Unity simulation per file: {path}')
    trial = trials[0]
    edges = []
    prev = None
    for r in rows:
        if r['mode'] == 4 and r['owner'] != -1:
            if {r['owner'], r['secondHolder']} != {0, 1} or not (r['leftPairs'] and r['rightPairs']):
                trial['violations'].append(['one_sided_tray', r['step']])
        if r['owner'] >= 0 and r['grip'] != 'Recovering':
            if not r['leftPairs' if r['owner'] == 0 else 'rightPairs']:
                trial['violations'].append(['missing_confirmed_pair', r['step']])
        if prev and prev['step'] == r['step']:
            continue
        if r['mode'] == 0 and r['success'] and (r['flowing'] or r['tiltDeg'] >= 55):
            trial['violations'].append(['unfinished_return', r['step']])
        if prev:
            for key in ('flowing', 'sliceReady', 'cuts', 'unlocked', 'success'):
                if r[key] != prev[key]:
                    edges.append([r['step'], key, r[key]])
        prev = r
    trial.update(events=edges, max_tilt_deg=max(r['tiltDeg'] for r in rows),
                 max_steady_steps=max(r['steadySteps'] for r in rows),
                 max_rise_mm=max(r['riseMm'] for r in rows),
                 last_axis_error_mm=prev['axisErrorMm'], flow_s=prev['validFlowSeconds'])
    return trial


if __name__ == '__main__':
    out = {p.stem: t for p in sorted(Path(sys.argv[1]).glob('*.ndjson')) if (t := inspect(p))}
    if not out:
        raise SystemExit('No simulation evidence')
    print(json.dumps(out, ensure_ascii=False, indent=2, allow_nan=False))
    if any(t['violations'] or t['unsupported_object_frames'] for t in out.values()):
        raise SystemExit(2)
