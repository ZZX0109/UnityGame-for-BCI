"""R06/F14. Offline AndyData Block 1 paired kinematics. See ACCEPTANCE.md.
Reference O06 (mapped joint coordinates), O08 (timestamps), O18 (strata).
Reads only existing local extracts, never device traces or identifying material.
"""
import argparse
import csv
import hashlib
import math
import re
from bisect import bisect_left
from collections import Counter, defaultdict
from pathlib import Path
from statistics import mean, median

from .common import ROOT, require, save, table

NAME = re.compile(r'(?:\d+-)?Participant_(\d+)_Group_([AB])_Session_(WE|NE1)_Block_1\.(info|jointangles)\.csv')
INFO = {'timestamp':'[s]', 'state':'[N/A]', 'trial':'[N/A]', 'start_position_ID':'[N/A]', 'target_diameter':'[mm]'}
JOINT = {'timestamp':'[s]', **{f'angle_jRightShoulder_{axis}':'[rad]' for axis in 'xyz'}}
METRICS = ('move_s', 'x_deg', 'y_deg', 'z_deg')


def read(path, schema):
    previous = -math.inf
    with path.open(encoding='utf-8-sig', newline='') as stream:
        source = csv.reader(stream)
        header, units = next(source, []), next(source, [])
        require(len(header)==len(set(header))==len(units) and schema.keys()<=set(header), 'schema')
        indices = [header.index(k) for k in schema]
        require([units[i] for i in indices]==list(schema.values()), 'units')
        for row in source:
            require(len(row)==len(header), 'truncated')
            values = tuple(float(row[i]) for i in indices)
            require(all(map(math.isfinite, values)) and values[0]>previous, 'time_or_nonfinite')
            previous = values[0]
            yield values


def trials(info, angles):
    # 100 Hz task events and ~60 Hz mapped angle samples share one recorded clock.
    frames = list(angles)
    times = [frame[0] for frame in frames]
    grouped = defaultdict(list)
    for stamp, state, trial, start, diameter in info:
        require(trial in range(1,25) and state.is_integer(), 'trial')
        grouped[int(trial)].append((stamp, int(state), start, diameter))
    for trial in range(1,25):
        events = grouped[trial]
        start = next((e for e in events if e[1]==3), None)
        end = next((e for e in events if e[1]==4), None)
        row = dict(trial=trial, start=None, diameter_mm=None, onset_s=None, hit_s=None,
                   outside=any(e[1]==5 for e in events), interrupted=any(e[1]==41 for e in events),
                   frame_count=0, reason='missing_event', **dict.fromkeys(METRICS))
        if start and end:
            a, b = start[0], end[0]
            require(start[2] in range(1,5) and start[3] in (30,60), 'target_code')
            require(all(e[2:]==start[2:] for e in events if e[1] in (2,3,4,5,41)), 'target_change')
            row.update(start=int(start[2]), diameter_mm=int(start[3]), onset_s=a, hit_s=b)
            left, right = bisect_left(times,a), bisect_left(times,b)
            span = [a, *times[left:right], b]
            if b<=a or not any(e[1]==2 and e[0]<a for e in events):
                row.update(reason='event_order')
            elif right-left<2 or max(y-x for x,y in zip(span,span[1:]))>2/60:
                row.update(reason='no_coverage')
            else:
                row.update(reason='ok', frame_count=right-left, move_s=b-a)
                for axis,key in enumerate(METRICS[1:],1):
                    row[key] = math.degrees(mean(f[axis] for f in frames[left:right]))
        yield row


def paired(rows):
    groups = defaultdict(list)
    people = set()
    for r in rows:
        pid = (r['subject'],r['group'])
        people.add(pid)
        if r['reason']=='ok':
            groups[pid,r['start'],r['diameter_mm'],r['condition']].append(r)
    for pid in sorted(people):
        for start in range(1,5):
            for size in (30,60):
                off,on = [groups[pid,start,size,c] for c in ('NE1','WE')]
                ok = len(off)==len(on)==3
                item = dict(subject=pid[0],group=pid[1],start=start,diameter_mm=size,
                            NE1=len(off),WE=len(on),complete=ok)
                for key in METRICS:
                    item[key] = mean(r[key] for r in on)-mean(r[key] for r in off) if ok else None
                yield item


def evaluate(source,out):
    require(not out.is_relative_to(ROOT) and not out.exists(), 'external_only')
    inputs, files, rows = {}, {}, []
    for path in source.rglob('*.csv'):
        match = NAME.fullmatch(path.name)
        if not match:
            continue
        subject, group, condition, kind = match.groups()
        key = (int(subject),group,condition,kind)
        require(key not in inputs, 'duplicate')
        inputs[key] = path
        files[path.name] = hashlib.sha256(path.read_bytes()).hexdigest()
    ids = {(s,g) for s,g,_,_ in inputs}
    require(len(ids)==12 and {s for s,_ in ids}==set(range(1,13)) and
            sum(g=='A' for _,g in ids)==6 and len(inputs)==48, 'incomplete_cohort')
    for subject,group in sorted(ids):
        for condition in ('NE1','WE'):
            key = (subject,group,condition)
            info = read(inputs[(*key,'info')],INFO)
            angles = read(inputs[(*key,'jointangles')],JOINT)
            rows.extend(dict(subject=subject, group=group, condition=condition, **r) for r in trials(info,angles))
    pairs = list(paired(rows))
    by_subject = []
    for subject,group in sorted(ids):
        valid = [r for r in pairs if r['subject']==subject and r['complete']]
        by_subject.append(dict(subject=subject,group=group,complete=len(valid),
            **{k:mean(r[k] for r in valid) if len(valid)==8 else None for k in METRICS}))
    summary = dict(doi='10.5281/zenodo.1472214', license='CC BY 4.0', credit='Pauline Maurice et al.',
                   block=1, trials=len(rows), status=dict(Counter(r['reason'] for r in rows)),
                   pairs=len(pairs), complete=sum(r['complete'] for r in pairs),
                   definition='WE minus NE1, first state 3 to first 4. Mean right shoulder joint coordinates.',
                   lift_s=None, trunk_m=None, torque_Nm=None, groups={})
    for group in ('A','B','all'):
        usable = [r for r in by_subject if (r['group']==group or group=='all') and r['complete']==8]
        summary['groups'][group] = dict(n=len(usable), **{
            k:median(r[k] for r in usable) if usable else None for k in METRICS})
    out.mkdir()
    table(out/'trials.csv',rows)
    table(out/'pairs.csv',pairs)
    table(out/'subjects.csv',by_subject)
    save(out/'sources.json',files)
    save(out/'summary.json',summary)
    print(summary)


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source',type=Path)
    parser.add_argument('out',type=Path)
    args = parser.parse_args()
    evaluate(args.source,args.out.resolve())
