"""P04. Join Unity suites by full test name. Supplemental profiles never replace primary results."""
import argparse
import collections
from pathlib import Path
import xml.etree.ElementTree as ET
from .common import ROOT, require, table, save
from .audit import csvrows


def suite(xml):
    root=ET.parse(xml).getroot()
    tests={}
    for row in root.iter('test-case'):
        name=row.get('fullname')
        require(name and name not in tests,'duplicate_id')
        why=row.findtext('failure/message') or row.findtext('reason/message') or ''
        tests[name]=(row.get('result'),' '.join(why.split())[:210])
    require(len(tests)==int(root.get('total'))>0,'not_run_or_incomplete')
    return tests


def ledger(original,first,latest,extras,exceptions):
    require(original.keys()<=first.keys() and first.keys()<=latest.keys(),'removed_test')
    require(set(exceptions)<=original.keys(),'unknown_history')
    counts=collections.Counter()
    records=[]
    for name,outcome in sorted(latest.items()):
        before=original.get(name,('new',''))[0]
        start=first.get(name,('new',''))[0]
        current=outcome[0]
        old=exceptions.get(name,'')
        supplements={k:v[name][0] for k,v in extras.items() if name in v}
        if before=='Passed' and current=='Failed': counts['new_failures']+=1
        if before=='Passed' and current=='Skipped': counts['new_skips']+=1
        if before=='Failed' and current=='Passed': counts['raw_recoveries']+=1
        if old=='Failed' and current=='Passed': counts['known_recovered']+=1
        if old=='Failed' and current=='Failed': counts['known_failed']+=1
        if old=='Skipped' and 'Passed' in supplements.values(): counts['known_skip_retested']+=1
        if current=='Skipped' and 'Passed' in supplements.values(): counts['skip_retested']+=1
        if current=='Failed' and old!='Failed': counts['outside_legacy_failures']+=1
        if start=='Passed' and current=='Failed':counts['first_run_regression']+=1
        records.append(dict(case=name,baseline=before,legacy_exception=old,first=start,latest=current,
            supplemental=supplements,primary_reason=outcome[1],first_reason=first.get(name,('',''))[1]))
    return records,{k:counts[k] for k in ('raw_recoveries','new_failures','new_skips','known_recovered',
        'known_failed','known_skip_retested','skip_retested','outside_legacy_failures','first_run_regression')}


def verify(old,evidence,out):
    require(not out.is_relative_to(ROOT) and not out.exists(),'external_only')
    exceptions={r['用例']:r['跨次汇总'] for r in csvrows(ROOT/'Docs/Integration/ExoOKR/REGRESSION.csv')}
    require(collections.Counter(exceptions.values())=={'Failed':42,'Skipped':8},'legacy_registry')
    original=suite(old)
    names=['allPlay1','allPlay2','recheck3','wrapAndExchange','exchange1','lastPlay','eegExtra1','cyl-nine',
           'cyl-compare','cylProbe','cyl30','meshDesk1','survey1','legacyCup1','legacyCup2']
    tests={n:suite(evidence/(n+'.xml')) for n in names}
    records,summary=ledger(original,tests['allPlay1'],tests['allPlay2'],
                           {k:tests[k] for k in names[2:]},exceptions)
    for name in ('edit3','r2Bench1'):
        tests[name]=suite(evidence/(name+'.xml'))
    summary['batches']={name:dict(collections.Counter(v[0] for v in cases.values()))
                        for name,cases in [('baseline',original),*tests.items()]}
    out.mkdir()
    table(out/'play-cases.csv',records)
    table(out/'primary-exceptions.csv',[r for r in records if r['latest']!='Passed' or r['legacy_exception']])
    save(out/'rollup.json',summary)
    print(summary)


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('old',type=Path)
    p.add_argument('evidence',type=Path)
    p.add_argument('out',type=Path)
    args=p.parse_args()
    verify(args.old,args.evidence,args.out.resolve())
