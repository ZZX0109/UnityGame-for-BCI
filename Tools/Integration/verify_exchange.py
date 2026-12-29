"""Check A's synthetic exchange index against the recorded steps and raw ownership.

Run from the project root with python -B Tools/Integration/verify_exchange.py
<batch>/pinch. The JSON report contains measurements and first failures, no poses.
"""
import argparse
import json
import math
import sys
from pathlib import Path

if __package__:
    from ..hoi_handover import read_file
else:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
    from hoi_handover import read_file


def check(ok, where, reason):
    if not ok:
        raise ValueError(f"{where}: {reason}")


def validate(summary, records, pads, releases):
    obj = summary['object_id']
    start, transfer, end = (summary[k] for k in ('acquire', 'transfer', 'release'))
    giver = summary['giver']
    receiver = 1 - giver
    check(summary['continuous_exchange'], transfer, 'raw ownership or support discontinuity')
    # Require the receiving hand to support the same item over consecutive
    # physics steps, in a single source epoch, through the actual handover.
    prior = None
    for step in range(transfer - 2, transfer + 1):
        pad = pads.get((obj, step, receiver))
        check(pad is not None and pad['valid'] and not pad['refusal'] and
              (pad['mask'] & 31).bit_count() >= 2, step, 'receiver contact missing')
        if prior:
            check(pad['epoch'] == prior['epoch'] and pad['revision'] == prior['revision'] + 1,
                  step, 'stale receiver contact')
        prior = pad

    expected = end - start + 2  # Cancel and next start share a physics step.
    check(len(records) == expected, 'index', 'unexpected row count')
    session = None
    holds = {}
    clock = -math.inf
    for seq, row in enumerate(records, 1):
        step = start + seq - 1
        phase, hand = 'hold', giver
        if step == start:
            phase = 'start'
        elif step == transfer:
            phase = 'cancel'
        elif step > transfer:
            step -= 1
            hand = receiver
            phase = 'start' if step == transfer else 'release' if step == end else 'hold'
        check(row['source'] == 'A' and row['input'] == 'SyntheticDesktop' and
              row['kind'] == 'grasp' and row['version'] == '1.0' and
              row['frameId'] == 'world-m' and row['sourceUnit'] == 's' and
              row['clock'] == 'UnityRealtime', seq, 'source or units')
        key = (row['runId'], row['session'], row['epoch'])
        if session is None:
            session = key
        check(all(key) and session == key, step, 'session or epoch changed')
        check(row['seq'] == seq and row['physicsStep'] == step and row['objectId'] == obj
              and row['phase'] == phase and row['hand'] == ('left', 'right')[hand],
              step, 'event order, object or side')
        check(math.isfinite(row['receivedTime']) and row['receivedTime'] >= clock and
              math.isfinite(row['sourceTime']) and row['sourceTime'] <= row['receivedTime'],
              step, 'clock regression')
        clock = row['receivedTime']
        token = row['holdId']
        if phase == 'start':
            check(token and token not in holds.values(), step, 'reused ownership')
            holds[hand] = token
        check(token == holds[hand], step, 'foreign ownership')
        # An opening command can precede a confirmed transfer or release.
        # While still bound it must be a tracked hold by the current owner.
        if phase in ('cancel', 'start'):
            check(not row['explicitOpen'], step, 'open on a new or cancelled hold')
        if phase == 'cancel':
            check(row['sourceEpoch'] == records[seq - 2]['sourceEpoch'] and
                  row['sourceSeq'] == records[seq - 2]['sourceSeq'], step, 'foreign cancellation')
            check(row['reason'] == 'binding_changed',
                  step, 'handover is not a release')
        else:
            pad = pads.get((obj, step, hand))
            check(pad is not None and row['sourceEpoch'] == pad['epoch'] and
                  row['sourceSeq'] == pad['revision'], step, 'source mismatch')
        if phase == 'hold':
            check(row['tracked'] and pad['held'], step, 'untracked or unbound hold')
        if phase == 'release':
            check(row['explicitOpen'] and row['tracked'] and
                  (obj, hand, row['sourceEpoch'], row['sourceSeq']) in releases,
                  step, 'missing explicit release')
        if phase == 'start':
            check(row['tracked'] and row['supported'] and row['supportMask'] == pad['mask'] and
                  pad['held'], step, 'unsupported start')
    return dict(objectId=obj, giver=giver, receiver=receiver, transfer=transfer, release=end,
                rows=len(records), overlap=summary['overlap_steps'], postRelease=summary['post_release'])


def audit(directory):
    trace = directory / 'events.ndjson'
    summary = read_file(trace)
    pads, releases = {}, set()
    with trace.open(encoding='utf8') as source:
        for line in source:
            if not line.strip():
                continue
            row = json.loads(line)
            if row.get('kind') == 'skin' and row['digit'] == 0:
                pads[row['id'], row['step'], row['hand']] = row
            elif row.get('GraspTransition') == 'GraspReleased' and row['PreviewCommand'] == 'Release':
                releases.add(tuple(row[k] for k in ('ObjectId', 'Hand', 'SourceEpoch', 'Revision')))
    with (directory / 'index.ndjson').open(encoding='utf8') as stream:
        return validate(summary, [json.loads(x) for x in stream], pads, releases)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pinch', type=Path)
    args = parser.parse_args()
    results = []
    for folder in sorted(args.pinch.glob('exchange-*')):
        if not folder.is_dir():
            continue
        try:
            results.append(dict(trial=folder.name, **audit(folder)))
        except (OSError, ValueError, TypeError, KeyError) as exc:
            results.append(dict(trial=folder.name, error=str(exc)))
    print(json.dumps(results, ensure_ascii=False, indent=2))
    return 0 if results and not any('error' in item for item in results) else 2


if __name__ == '__main__':
    raise SystemExit(main())
