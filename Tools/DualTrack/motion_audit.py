"""Compare fresh, subject-disjoint R6 E13/E16 runs to the archived metrics."""
import argparse
import json
from pathlib import Path
from .common import ROOT, require, save, table


def load(path):
    return json.loads(path.read_text(encoding='utf8'))


def metrics(group, training, expected):
    require(group['motions'].keys()==expected.keys(), 'cohort')
    train = set(training)
    require(set(group['training']+group.get('extended',[]))==train, 'training')
    require(not {k[:2] for k in expected} & {k[:2] for k in train}, 'subject_overlap')
    values = {}
    for clip,data in group['motions'].items():
        for r in data['rows']:
            k = clip,r['mask'],r['mode']
            require(k not in values, 'duplicate')
            values[k] = r
    return values


def compare(base,extended,out):
    require(not out.is_relative_to(ROOT) and not out.exists(), 'external_only')
    rows, repeated, checks = [], [], {}
    meta = [load(d/'manifest.json') for d in (base,extended)]
    require(meta[0]['training']==meta[1]['training'] and meta[0]['manifests']==meta[1]['manifests'], 'split')
    for d,m in zip((base,extended),meta):
        faults = load(d/'faults.json')['rows']
        require(faults and all(x['untrusted_enabled']==0 for x in faults), 'unsafe')
        checks[d.name] = dict(sha=m['sha'],faults=len(faults),frames=m.get('extended_frames',m['frames']))
    for batch in ('old','new','additional'):
        archive = load(ROOT/f'Docs/R6/R61/native/body-{batch}.json')['motions']
        fresh = [metrics(load(d/(batch+'.json')),m['training']+m.get('extended',[]),archive)
                 for d,m in zip((base,extended),meta)]
        for clip,source in archive.items():
            require(len(source['rows'])==9, 'reference')
            for ref in source['rows']:
                k = clip,ref['mask'],ref['mode']
                now = fresh[int(ref['mode']=='expanded')][k]
                if ref['mode']=='ground':
                    other = fresh[1][k]
                    repeated.append(abs(now['mean_mm']['world']-other['mean_mm']['world']))
                worst,frame = now['worst_mm_frame']
                diff = dict(world_delta=now['mean_mm']['world']-ref['mean_mm']['world'],
                            root_delta=now['mean_mm']['root']-ref['mean_mm']['root'],
                            worst_delta=worst-ref['worst_mm_frame'][0])
                rows.append(dict(batch=batch,clip=clip,points=k[1],mode=k[2],n=now['n'],
                    world_mm=now['mean_mm']['world'],root_mm=now['mean_mm']['root'],
                    worst_mm=worst,worst_frame=frame,first_gt80=now['first_gt80'],
                    changed_events=(frame,now['first_gt80'],now['n'],now['flips'])!=
                    (ref['worst_mm_frame'][1],ref['first_gt80'],ref['n'],ref['flips']),**diff))
    require(len(rows)==len({(r['clip'],r['points'],r['mode']) for r in rows})==99,'coverage')
    summary = dict(sources=checks,rows=len(rows),changed_events=sum(r['changed_events'] for r in rows),
                   max_repeat_delta_mm=max(repeated),max_abs_delta_mm={
                       k:max(abs(r[k]) for r in rows) for k in diff})
    out.mkdir()
    table(out/'metrics.csv',rows)
    save(out/'results.json',summary)
    print(summary)


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for k in ('base','extended','out'):
        p.add_argument(k,type=Path)
    args=p.parse_args()
    compare(args.base,args.extended,args.out.resolve())
