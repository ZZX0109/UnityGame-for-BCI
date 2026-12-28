"""Read-only, independent checks over existing repository evidence and new trial outputs."""
from collections import Counter,defaultdict
from pathlib import Path
import csv
import json
import sys
from .common import ROOT,require,table,save,read_input,freeze
from .experiment import score


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def csvrows(path):
    with path.open(encoding='utf-8-sig',newline='') as f:
        return list(csv.DictReader(f))


def archived(out):
    doc=ROOT/'Docs/R6/R61'
    poses=read(doc/'native/body-new.json')
    fusion=read(doc/'contact/fusion-new.json')
    training={name.split('_')[0] for name in fusion['training']}
    subjects={name.split('_')[0] for name in poses['motions']}
    require(not training&subjects,'participant_overlap')
    body=[]
    for name in ('14_20','15_01','17_02'):
        rows=poses['motions'][name]['rows']
        require({(r['mask'],r['mode']) for r in rows}==
                {(n,m) for n in (3,4,6) for m in ('fusion','ground','expanded')},'missing_cells')
        for r in rows:
            value,frame=r['worst_mm_frame']
            body.append(dict(source='archive_only',motion=name,points=r['mask'],mode=r['mode'],
                frames=r['n'],world_mm=r['mean_mm']['world'],root_mm=r['mean_mm']['root'],
                worst_mm=value,worst_frame=frame,first_above_80=r['first_gt80'],
                baseline=poses['baseline'],expanded=poses['expanded']))
    table(out/'body.csv',body)
    recorded=read(doc/'followup/recorded.json')
    summary=[]
    for group in recorded['groups']:
        rows=[x for x in recorded['rows'] if all(x[k]==group[k] for k in
              ('task','release_tick','rest','calibrated'))]
        require(len(rows)==group['n'] and Counter(x['result'] for x in rows)==group['outcomes'],'bad_counts')
        require(len(set(x['person'] for x in rows))==len(rows),'duplicate_subject')
        summary.append(dict(source='archive_only',tested=recorded['sha'],**group,
                            release_ms=group['release_tick']*20,completed=group['outcomes'].get('completed',0)))
    table(out/'recorded.csv',summary)
    return dict(training_people=sorted(training),held_out=sorted(subjects),body=len(body),historical=len(recorded['rows']))


def audit(path,out):
    require(not out.is_relative_to(ROOT),'external_only')
    out.mkdir()
    results=read(path/'results.json')
    checked=[]
    for s in results['trials']:
        folder=path/s['case']
        trial=read(folder/(s['mode']+'.json'))
        inp=read_input(folder/'input.json')
        require(freeze(inp)['hash']==s['input_hash'],'wrong_input')
        trace=trial['frames']
        require(all(x['ms']==i*10 and x['measured'] is None and
                    (x['source_ms'] is None or x['source_ms']<=x['ms']) for i,x in enumerate(trace)),'noncausal')
        require(not any(x['stop'] or x['fault'] for x in trace[:-1]),'continued_after_stop')
        ok,events,reason,first=score(trace)
        require((ok,events,reason,first)==(s['completed'],s['events'],s['reason'],s['first_ms']),'score_mismatch')
        require(not ok or (len(events)==10 and trace[-1]['table'] and trace[-1]['owner'] is None and
            trace[-1]['settle_ms']>=400 and trace[-1]['released']),'unverified_finish')
        if 'task_pair_id' in s:require(s['pair_id']!=s['task_pair_id'],'pair_identity')
        checked.append(dict(case=s['case'],mode=s['mode'],revision=s['revision'],pair=s['pair_id'],
            run=s['run_id'],frames=len(trace),input_hash=s['input_hash'],complete=ok,first_ms=first,reason=reason))
    table(out/'checked.csv',checked)
    group=defaultdict(list)
    for filename in ('matrix.csv','challenges/opposed.csv'):
        for r in csvrows(path/filename):
            key=tuple(r[k] for k in ('kind','mode','side','grip','fault'))
            group[key].append(r)
    counts=[]
    for key,rows in group.items():
        require(len(set(r['seed'] for r in rows))==len(rows),'duplicate_condition')
        counter=Counter(r['reason'] for r in rows)
        completed=sum(x['completed']=='True' for x in rows)
        if key[-1]:require(completed==0,'fault_passed')
        counts.append(dict(zip(('kind','mode','side','grip','fault'),key),started=len(rows),
            seeds=[r['seed'] for r in rows],complete=completed,unknown=counter['unknown_contact'],
            established=len(rows)-counter['unknown_contact'],outcomes=dict(counter)))
    table(out/'strata.csv',counts)
    # Recovery comparison across distinct controlled conditions. These are not identical trajectories.
    pairs=[]
    for kind,mode,side,grip,fault in group:
        if grip!='cup':continue
        a=group[kind,mode,side,grip,fault]
        b=group.get((kind,mode,side,'opposed',fault),[])
        aok=sum(x['completed']=='True' for x in a)
        bok=sum(x['completed']=='True' for x in b) if b else None
        pairs.append(dict(kind=kind,mode=mode,side=side,fault=fault,reference=aok,candidate=bok,
                          delta=bok-aok if b else None,paired_input=False))
    table(out/'different_grips.csv',pairs)
    summary=dict(revision=results['revision'],independent_checks=len(checked),started=sum(x['started'] for x in counts),
        completed=sum(x['complete'] for x in counts),unknown=sum(x['unknown'] for x in counts),
        archived=archived(out))
    save(out/'audit.json',summary)
    print(summary)


if __name__=='__main__':
    audit(Path(sys.argv[1]).resolve(),Path(sys.argv[2]).resolve())
