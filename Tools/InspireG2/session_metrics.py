"""Read-only quality metrics for G2 sample streams and optional intent annotations.

Use independent, labelled intent decisions. Never infer user intent from the
hand pose, and never dispatch a historical marker as a new motion command.
"""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
from statistics import median
from verify_record import inspect, require

MODEL = Path(__file__).resolve().parents[2] / 'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json'


def decisions(path, markers):
    keys = [(m['trial'], m['clock'], m['eventId']) for m in markers]
    require(len(keys) == len(set(keys)), 'duplicate event key')
    by_key = dict(zip(keys, markers))
    counts, lag, seen = Counter(), [], set()
    for line in path.read_text(encoding='utf-8-sig').splitlines():
        label = json.loads(line)
        key = tuple(label[k] for k in ('trial', 'clock', 'eventId'))
        truth = label['expected']
        require(key not in seen and truth in ('open', 'close', 'rest'), 'duplicate or unknown truth')
        seen.add(key)
        start, end = float(label['begin']), float(label['end'])
        require(0 <= start < end and math.isfinite(end), 'bad label interval')
        m = by_key.get(key)
        value = 'reject'
        if m:
            require(m['source'] == label['source'], 'source mismatch')
            require(m['kind'] in ('open', 'close', 'rest'), 'not an intent')
            if start <= m['time'] < end:
                value = m['kind']
                if value == truth and value != 'rest':
                    lag.append(1000 * (m['time']-start))
            else:
                counts['outside_window'] += 1
        counts[truth + '/' + value] += 1
        counts['rejects'] += value == 'reject'
        counts['rests'] += truth == 'rest'
        counts['false_triggers'] += truth == 'rest' and value in ('open', 'close')
    require(seen, 'empty truth file')
    unmatched = [e['eventId'] for k, e in by_key.items()
                 if k not in seen and e['kind'] in ('open', 'close', 'rest')]
    require(not unmatched, 'unmatched decision IDs ' + str(unmatched))
    return dict(trials=len(seen), counts=dict(counts), rejection_fraction=counts['rejects']/len(seen),
                false_trigger_per_rest=counts['false_triggers']/counts['rests'] if counts['rests'] else None,
                median_correct_action_latency_ms=median(lag) if lag else None)


def summarize(file, model=MODEL, truth=None):
    totals = inspect(file, model)
    previous = valid = None
    modes = Counter()
    silent = []
    outages = []
    markers = []
    first_loss = None
    with file.open(encoding='utf-8-sig') as f:
        for line in f:
            row = json.loads(line)
            x = row['target']
            t = row['input']['time']
            markers.extend(row.get('annotations') or [])
            gap = previous is not None and t - previous > .150000001
            if gap:
                silent.append([previous, t])
            if row.get('optimize') and x['valid']:
                modes[x['algorithm']] += 1
            if not x['valid'] and first_loss is None:
                first_loss = t
            if x['valid']:
                if first_loss is not None or gap:
                    jump = max(abs(a-b) for a,b in zip(valid, x['q'])) if valid else None
                    outages.append(dict(invalid_start=first_loss, recovered=t, max_channel_jump_rad=jump))
                    first_loss = None
                valid = x['q']
            previous = t
    if first_loss is not None:
        outages.append(dict(invalid_start=first_loss, recovered=None, max_channel_jump_rad=None))
    return dict(recording=totals, invalid_intervals=outages, silent_intervals=silent,
                actual_modes_on_valid_optimized_requests=dict(modes),
                actual_B_per_valid_request=modes['B']/sum(modes.values()) if modes else None,
                labelled_intent=decisions(truth, markers) if truth else None)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('file', type=Path)
    parser.add_argument('--model', type=Path, default=MODEL)
    parser.add_argument('--truth', type=Path)
    args = parser.parse_args()
    print(json.dumps(summarize(args.file, args.model, args.truth), indent=2, allow_nan=False))
