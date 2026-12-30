from pathlib import Path
import csv, re,sys
from collections import Counter
from xml.etree import ElementTree as ET
d=Path(__file__).resolve().parents[1]/sys.argv[1]
xml=ET.parse(d/'tests.xml')
test,=[t for t in xml.iter('test-case') if t.get('fullname')=='Neuralife.VirtualHand.PlayTests.KitchenHullCheck.C_CutRenderedChordCoverage']
assert test.get('result')=='Passed'
rows=[]
for line in (d/'unity.log').read_text(encoding='utf8',errors='replace').splitlines():
 if line.startswith('[CookWitness] '):
  record=dict(re.findall(r'(\w+)=(\S+)',line))
  a=dict(phase=line.split()[1],piece='0')
  a.update(record)
  rows.append(a)
assert Counter(q['region'] for q in rows)=={'Tail':8,'Slice':12}
assert len({(q['phase'],q['piece']) for q in rows})==len(rows)
for q in rows:
 assert int(q['points'])==int(q['pairs'])>0 and int(q['missing'])==0
 assert int(q['exposed'])==0 and 0<=float(q['maxUm'])<=1
 assert int(q['controls'])==2*int(q['points']) and float(q['minControlUm'])>1
 assert 0<=int(q['contradictions'])<=int(q['closestMisses'])
with (d/'凸包逐次核对.csv').open('w',encoding='utf-8-sig',newline='') as f:
 w=csv.DictWriter(f,fieldnames=list(rows[0]))
 w.writeheader()
 w.writerows(rows)
for region in ['Tail','Slice','Both']:
 rr=[q for q in rows if region=='Both' or q['region']==region]
 print(region,{k:sum(int(q[k]) for q in rr) for k in ['pairs','missing','exposed','closestMisses','contradictions','controls']},'maxUm',max(float(q['maxUm']) for q in rr),'minControlUm',min(float(q['minControlUm']) for q in rr))
