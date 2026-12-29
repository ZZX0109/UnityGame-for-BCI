"""Verify local denominators without reading private raw recordings into a report."""
import csv
from collections import Counter
from itertools import groupby
import json
from pathlib import Path
import sys
from .common import ROOT, table, require, save
from .batch_review import sha
from .ledger import suite


def check(base,out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    files=[]
    facts={}
    def source(rel):
        p=base/rel
        require(p.is_file(),rel)
        files.append(dict(file=rel,sha256=sha(p)))
        return p
    def read(rel,n=None):
        with source(rel).open(encoding='utf-8-sig') as f:items=list(csv.DictReader(f))
        require(n is None or len(items)==n,rel+' count')
        return items
    for path in ('BEdit1','BEdit2','BFullEdit','BPlay1'):
        xml=suite(source(path+'/results.xml'))
        facts[path]=dict(Counter(r[0] for r in xml.values()))
        require(sum(facts[path].values())==len(xml),'suite')
    require('[Unified] smoke scenes=31 errors=0' in source('BSmoke2/smoke.log').read_text(encoding='utf8',errors='replace'),'player')
    builds=[source(batch+'/trees.txt').read_text(encoding='utf-8-sig').splitlines()
            for batch in ('BEdit2','BFullEdit','BWindows','BFullPlay')]
    require(len(builds[0])==4 and all(r==builds[0] for r in builds),'different_trees')
    facts['unity_source']=builds[0]
    original=read('Review/results.csv',22)
    next_run=read('Resume/results.csv',24)
    for x,y in zip(original,next_run):
        require(all(x[k]==y[k] for k in ('case','mode','policy','strength','input_hash','events','completed',
            'reason','first_ms','classification','takeovers')),'changed_reference')
    for rel in ('Review/matrix.csv','Review/challenges/opposed.csv'):
        r=read(rel,315)
        normal=[v for v in r if v['fault']=='']
        require(len(normal)==45 and not any(v['completed']=='True' and v['fault'] for v in r),'false_success')
        facts[rel]=dict(normal=len(normal),completed=sum(v['completed']=='True' for v in normal))
    r=read('Review/challenges/protection.csv',36)
    require(all(v['post_stop_commands']=='0' and v['task_complete']=='False' for v in r),'post_stop')
    require(sum(v['drop']=='True' for v in r)==2,'drop_count')
    r=read('B1_experiment/probe.csv',44)
    require(all(v['received']=='True' and float(v['tip_mm'])>0 for v in r),'tip')
    read('B1/sensitivity.csv',312)
    read('B2b/static.csv',2106)
    read('B2b/paths.csv',144)
    read('B2design/summary.csv',30)
    for name,n in (('B2plate',21384),('B2compact',32076)):
        results=read(name+'/summary.csv')
        require(sum(int(v['n']) for v in results)==n,'plate_rows')
        for h,group in groupby(results,key=lambda row:row['height_mm']):
            rows=list(group)
            facts[name+'-'+h]=dict(n=sum(int(v['n']) for v in rows),clash=sum(int(v['clash']) for v in rows),
                min_mm=min(float(v['min_mm']) for v in rows),strap_mm=max(float(v['max_strap_mm']) for v in rows))
    r=read('B4b/trials.csv',840)
    require(len({x['instance'] for x in r})==120,'paired')
    for _,g in groupby(r,key=lambda v:v['instance']):
        v=list(g)
        require(len(v)==7 and len({y['hash'] for y in v})==1 and len({y['policy'] for y in v})==7,'identity')
    facts['groups']=read('B4b/groups.csv',42)
    for group in ('original','holdout'):
        matched=[x for x in read('B4b/paired.csv',720) if x['group']==group and x['original']=='need_slew']
        facts[group+'-paired']={k:sum(v[k]=='True' for v in matched) for k in ('gained','lost','both')}
        facts[group+'-paired']['both_time_delta_mean_ms']=sum(float(v['time_delta_ms']) for v in matched if
            v['both']=='True')/max(1,facts[group+'-paired']['both'])
    r=read('B5b/coverage.csv',60)
    facts['long_qualified']=sum(v['eligible']=='True' and v['release_tick']=='414' for v in r)
    read('B5b/synthetic.csv',14)
    decisions=read('B5input/stages.csv',12)
    require(all(v['post_stop']=='0' and v['task_complete']=='False' for v in decisions),'terminal')
    read('B6/fits.csv',632)
    read('B6/per_digit.csv',160)
    arm=read('B6-arm.csv')
    facts['arm']=[]
    for i in range(5):
        row=[v for v in arm if v['case']==str(i)]
        facts['arm'].append(dict(case=i,first=next((v['frame'] for v in row if float(v['gap_mm'])>0),None),
            maximum=max(float(v['gap_mm']) for v in row),min_clearance=min(float(v['clearance_mm']) for v in row)))
    read('B7events/faults.csv',56)
    read('B7seat/reach.csv',300)
    r=read('B7seat/parking.csv',6)
    require(all(v['post_stop']=='0' and v['complete']=='False' for v in r),'parking')
    facts['cross']=json.loads(source('B7mj/summary.json').read_text())
    require(facts['cross']['steps']==6840 and facts['cross']['source_dll'].lower()==
            sha(base/'Windows-4e26fee6/Neuralife_Data/Managed/Neuralife.R6.dll'),'source')
    read('BFinal/corners/pairs.csv',132)
    save(out/'facts.json',facts)
    table(out/'sources.csv',files)
    print('Verified',len(files),'local artifact references')


if __name__=='__main__':
    check(Path(sys.argv[1]),Path(sys.argv[2]))
