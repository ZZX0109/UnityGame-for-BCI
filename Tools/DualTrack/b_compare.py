"""B8: match original and previous cases by full names. Never substitute a filtered run."""
from collections import Counter
import sys
from pathlib import Path
import xml.etree.ElementTree as ET
from .common import ROOT, save, require, table
from .ledger import suite, ledger
from .audit import csvrows
from .batch_review import sha


def compare(old,previous,base,out,*supplemental):
    require(not out.resolve().is_relative_to(ROOT) and not out.exists(),'new_external')
    history=previous/'allPlay2.xml'
    current=base/'BFullPlay/results.xml'
    refs=[]
    def read(p):
        cases=suite(p)
        totals=Counter(r[0] for r in cases.values())
        node=ET.parse(p).getroot()
        require(all(totals[k]==int(node.get(k.lower(),'0')) for k in ('Passed','Failed','Skipped','Inconclusive')),'xml_totals')
        refs.append(dict(source=p.parent.name+'/'+p.name,sha256=sha(p),total=len(cases),
            passed=totals['Passed'],failed=totals['Failed'],skipped=totals['Skipped'],inconclusive=totals['Inconclusive']))
        return cases
    original,first,latest=map(read,[old,history,current])
    require(len(first)==426 and sum(v[0]=='Failed' for v in first.values())==32,'wrong_reference')
    registry={r['用例']:r['跨次汇总'] for r in csvrows(ROOT/'Docs/Integration/ExoOKR/REGRESSION.csv')}
    cups=read(previous/'basecups.xml')
    require(len(cups)==5 and cups.keys()<=first.keys(),'cup_set')
    exchanges={k for k in first if k.rsplit('.',1)[-1].startswith('DeskExchange')}
    require(len(exchanges)==9,'exchange_set')
    supplements={}
    sources=(base/'BFullPlay/trees.txt').read_text(encoding='utf-8-sig').splitlines()
    for p in [base/'BFullEdit',base/'BWindows',base/'BEdit2',*supplemental]:
        require((p/'trees.txt').read_text(encoding='utf-8-sig').splitlines()==sources,'wrong_source')
    for p in supplemental:
        require(p.name not in supplements,'duplicate_batch')
        supplements[p.name]=read(p/'results.xml')
    # A renamed or removed case is counted as not covered, never as recovered.
    absent=first.keys()-latest.keys()
    all_latest={**latest,**{k:('Uncovered','missing full test name') for k in absent}}
    rows,counts=ledger(original,first,all_latest,supplements,registry)
    # A matching test ID alone cannot establish recovery when its inputs,
    # environment, or wrist degrees of freedom have changed. Classify a
    # release only if its run carries the explicit comparison manifest.
    basis_path=base/'comparison_basis.json'
    basis={}
    if basis_path.exists():
        import json
        with basis_path.open(encoding='utf-8-sig') as stream:
            manifest=json.load(stream)
        require(manifest['sha']==sources[0], 'wrong_basis_revision')
        basis=manifest['changes']
        require(set(basis)<=latest.keys() and all(basis.values()), 'unknown_basis')
    focus=Counter()
    for r in rows:
        name=r['case']
        r['group']='cups' if name in cups else 'exchange' if name in exchanges else ''
        r['priority']=name.endswith(('.AssessmentPourManual','.DeskExchangeCylinderFromLeft'))
        r['changed_condition']=basis.get(name,'')
        if r['first']=='Failed' and name in basis and r['latest']=='Passed':
            r['change']='different_condition_pass'
        elif r['first']=='Failed':
            r['change']={'Passed':'recovered','Failed':'still_failed'}.get(r['latest'],'not_covered')
        elif r['latest']=='Failed':r['change']='new_failure'
        elif r['latest']=='Passed':r['change']='additional_pass' if r['first']=='new' else 'passed'
        else:r['change']='not_covered'
        focus[r['change']]+=1
    def report(label):
        a=[r for r in rows if r['group']==label]
        return {k:dict(Counter(r[k] for r in a)) for k in ('baseline','first','latest')}
    total=dict(changes=dict(focus),missing=sorted(absent),cups=report('cups'),exchange=report('exchange'),
               legacy=counts,source=sources,changed_conditions=basis)
    edit=read(base/'BFullEdit/results.xml')
    out.mkdir()
    table(out/'play.csv',rows)
    for name,test in [('old32',lambda r:r['first']=='Failed'),('focus',lambda r:r['group'] or r['priority']),
                      ('remaining',lambda r:r['latest']!='Passed')]:
        selected=[r for r in rows if test(r)]
        if selected:table(out/(name+'.csv'),selected)
    other=[dict(case=k,primary=r[0],why=r[1],supplemental={tag:c[k][0] for tag,c in supplements.items() if k in c})
           for k,r in edit.items() if r[0]!='Passed']
    if other:table(out/'edit_exceptions.csv',other)
    table(out/'sources.csv',refs)
    save(out/'summary.json',total)
    print(total)


if __name__=='__main__':
    compare(*map(Path,sys.argv[1:]))
