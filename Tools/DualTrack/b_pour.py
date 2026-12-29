"""O14 style read-only control audit. A source verdict never certifies a new run."""
import gzip
import json
import math
import sys
from pathlib import Path
from .common import ROOT, require, save
from .batch_review import sha


def audit(records):
    previous = session = first = last = None
    counts = [0] * 4
    scored = held_together = 0
    tasks = set()
    for row in records:
        if row.get('kind') == 'input':
            require(row['schema'] == 'hoi/2' and row['source'] == 'SyntheticDesktop', 'source')
            require(type(row['step']) is int and row['step'] > 0 and row['session'], 'identity')
            if first is None:
                session, first = row['session'], row['step']
            require(row['session'] == session and (previous is None or row['step'] == previous + 1),
                    'discontinuous')
            previous = row['step']
            require(type(row['left']) is bool and type(row['right']) is bool, 'intent')
            counts[row['left'] + 2 * row['right']] += 1
        elif row.get('kind') == 'task':
            require(type(row['step']) is int and (last is None or row['step'] == last+1), 'unaligned_task')
            tasks.add(row['step'])
            require(row['task'] == 'PourMilk' and type(row['poured']) is bool, 'wrong_task')
            require(all(math.isfinite(row[k]) and row[k] >= 0 for k in ('receivedL','spillL')), 'volume')
            last = row["step"]
            final = row
            scored += row['poured']
            held_together += row.get('bothSupported') is True
    require(previous is not None and last == previous and len(tasks) == sum(counts), 'incomplete')
    return dict(first=first,last=last,frames=sum(counts),neither=counts[0],left=counts[1],
                right=counts[2],both_intent=counts[3],explicit_both_supported=held_together,
                recorded_scored_steps=scored,received_ml=final['receivedL']*1000,
                spill_ml=final['spillL']*1000,no_concurrent_input=counts[3]==0,
                over_30ml=final['spillL']>.030,verdict='input_only')


def run(path, out):
    require(not out.resolve().is_relative_to(ROOT), 'local_evidence_only')
    opener = gzip.open if path.suffix == '.gz' else open
    with opener(path,'rt',encoding='utf-8-sig') as f:
        result = audit(json.loads(line) for line in f)
    save(out, dict(result,sha256=sha(path)))
    print(result)


if __name__ == '__main__':
    run(*map(Path,sys.argv[1:]))
