"""S04/T06. Read-only replay of 3D-ARM-Gaze v1.0.0 test_RNP_after_pauses.
O08: timestamp domain within one capture. O10: vendor validity/exclusion lists.
O19: independent shortest-angle and world-coordinate end-effector residuals.
"""
import argparse
from bisect import bisect_right
from collections import Counter, defaultdict
import hashlib
import json
import math
from pathlib import Path
from statistics import median
from .bench import choose
from .common import require, ROOT, save, table

PHASE = 'test_RNP_after_pauses.json'


def vector(sample, name, axes='xyz'):
    v = tuple(sample[name][k] for k in axes)
    require(all(map(math.isfinite,v)), 'nonfinite')
    return v


def angle(a, b, rotation=False):
    length = math.hypot(*a)*math.hypot(*b)
    require(length>0, 'empty_direction')
    cos = sum(x*y for x,y in zip(a,b,strict=True))/length
    return math.degrees(math.acos(min(1.,abs(cos) if rotation else max(-1.,cos))))*(2 if rotation else 1)


def sight(sample):
    if any(sample[side+'EyeValidity']!=31 for side in ('left','right')):
        return None
    # Angle between each ray and the displayed target, never infer a click from gaze.
    target = vector(sample,'tgtPos')
    residuals = []
    for side in ('left','right'):
        eye = vector(sample,side+'EyeOriginPos')
        direction = vector(sample,side+'EyeDirectionPos')
        ray = tuple(t-x for t,x in zip(target,eye))
        if not math.hypot(*direction) or not math.hypot(*ray):
            return None
        residuals.append(angle(direction,ray))
    return sum(residuals)/2


def samples(path):
    # Original v1 has one sample per line. Avoid materializing multi-GB arrays.
    with path.open(encoding='utf-8-sig') as f:
        require(next(f,'').strip()=='{"samples":[', 'format')
        last = False
        for line in f:
            line = line.strip()
            if last:
                require(line==']}' and not f.read().strip(), 'suffix')
                return
            last = not line.endswith(',')
            yield json.loads(line.removesuffix(','))
    raise ValueError('truncated')


def classify(stream, excluded, bounds, targets):
    n = excluded['number_of_original_data']
    skip = dict(zip(excluded['indexs'],excluded['timestamps'],strict=True))
    require(len(skip)==len(excluded['indexs']) and all(0<=i<n for i in skip), 'exclusions')
    require(len(bounds)%2==0 and bounds==sorted(bounds) and all(map(math.isfinite,bounds)), 'interval')
    delay = total = 0
    prev = -math.inf
    for i,r in enumerate(stream):
        total += 1
        t = r['timestamp']
        require(math.isfinite(t) and t>prev and i<n, 'time')
        prev = t
        if i in skip:
            require(skip[i]==t, 'index_clock')
        if r['expeInPause']:
            delay = 3
        if i==n-1:
            reason = 'last'
        elif delay:
            reason = 'pause_and_two'
        elif r['returnInitNeutralPosture']:
            reason = 'neutral'
        elif r['tgtNumber'] not in range(200):
            reason = 'setup'
        elif r['tgtNumber'] in targets:
            reason = 'discard_target'
        elif i in skip or bisect_right(bounds,t)%2:
            reason = 'sensor'
        else:
            reason = 'ok'
        delay = max(0,delay-1)
        yield r,reason
    require(total==n and n>1,'count')


def replay(stream,excluded,bounds,targets,case):
    counts = Counter()
    groups = defaultdict(list)
    exclusions = defaultdict(Counter)
    binocular = 0
    for r,reason in classify(stream,excluded,bounds,targets):
        counts[reason]+=1
        if reason!='ok':
            exclusions[r['tgtNumber']][reason]+=1
            continue
        observed,shown = [vector(r,'endEff'+arm+'Pos') for arm in ('Virt','Cust')]
        previous,displayed = [vector(r,'endEff'+arm+'Quat','xyzw') for arm in ('Virt','Cust')]
        gaze = sight(r)
        if gaze is not None:
            binocular+=1
            require(choose({'object':vector(r,'tgtPos')[0]}, 'object', False, observed[0],share=.5) is None,
                    'unconfirmed_action')
        groups[r['tgtNumber']].append((1000*math.dist(observed,shown),angle(previous,displayed,True),gaze))
    results = []
    for k in range(200):
        values = groups[k]
        both = [a[2] for a in values if a[2] is not None]
        results.append(dict(subject=case,target=k,frames=len(values),eyes=len(both),
                   omissions=dict(exclusions[k]),
                   status='excluded' if k in targets else 'absent' if not values else 'usable',
                   position_mm=median(r[0] for r in values) if values else None,
                   orientation_deg=median(r[1] for r in values) if values else None,
                   gaze_deg=median(both) if both else None))
    return results,dict(counts),binocular


def evaluate(source,out):
    require(not out.is_relative_to(ROOT) and not out.exists(), 'external_only')
    rows,files = [],{}
    summary = dict(doi='10.5281/zenodo.10567366',credit='Bianca Lento et al.',license='Apache-2.0',
                   phase=PHASE, execution='no independent confirmation', subjects={})
    for subject in ('s1','s2'):
        def locate(prefix):
            paths = [p for p in (source/(subject+'-'+prefix+PHASE),source/subject/(prefix+PHASE)) if p.is_file()]
            require(len(paths)==1,'missing_or_duplicate')
            with paths[0].open('rb') as f:
                files[subject+'/'+prefix+PHASE] = hashlib.file_digest(f,'sha256').hexdigest()
            return paths[0]
        a,b,c = [json.loads(locate('exclude_'+name+'_').read_text(encoding='utf8'))
                 for name in ('indexs','times','targets')]
        sliced,counts,binocular = replay(samples(locate('')),a,b['indices'],c['targets'],subject)
        rows.extend(sliced)
        summary['subjects'][subject] = dict(total=a['number_of_original_data'],reasons=counts, binocular=binocular,
            targets=dict(Counter(r['status'] for r in sliced)), unconfirmed_commands=0,
            **{k:median(vals) if (vals:=[r[k] for r in sliced if r[k] is not None]) else None
               for k in ('gaze_deg','position_mm','orientation_deg')})
    out.mkdir()
    table(out/'targets.csv',rows)
    save(out/'sources.json',files)
    save(out/'summary.json',summary)
    print(summary)


if __name__=='__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('source',type=Path)
    p.add_argument('out',type=Path)
    args = p.parse_args()
    evaluate(args.source,args.out.resolve())
