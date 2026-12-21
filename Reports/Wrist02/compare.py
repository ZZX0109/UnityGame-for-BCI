"""Compare anonymous Unity section exports. Run in project root after Wrist02Tests."""
import csv
import math
import sys
from pathlib import Path

def rows(path):
    with open(path,encoding='utf-8-sig') as f:
        data=list(csv.DictReader(f))
    table={(r['trial'],r['side'],r['mode'],int(r['depth'])):r for r in data}
    assert len(data)==len(table), 'duplicate rows'
    return table

def dist(a,b,prefix):
    return math.dist([float(a[prefix+c]) for c in 'xyz'],[float(b[prefix+c]) for c in 'xyz'])

base=rows(Path(__file__).with_name('legacy.csv'))
new=rows(sys.argv[1] if len(sys.argv)>1 else 'Library/Wrist02.csv')
assert len(base)==348 and base.keys()<=new.keys()
assert len(new)==14*2*3*6
for k,r in new.items():
    assert r['unit']=='mm' and int(r['hits'])>0 and float(r['seam'])<1, k
    assert all(int(r[a])==0 for a in ['badNormals','collapsed','invalidWeights']), k
    if k in base:
        assert all(dist(r,base[k],p)<.01 for p in 'wpt'), k
    if k[2]=='fixed':
        full=new[k[:2]+('full',k[3])]
        assert all(dist(r,full,p)<.001 for p in 'wpte'), k
        if k[3]<=20:
            assert all(abs(float(r[h])-float(full[h]))<.05 for h in ['width','thick']), k

print('rows',len(new),'max seam mm',max(float(r['seam']) for r in new.values()))
for p in 'wpt':
    print('max legacy delta mm',p,max(dist(new[k],r,p) for k,r in base.items()))
    print('max full vs short mm',p,max(dist(r,new[k[:2]+('short',k[3])],p) for k,r in new.items() if k[2]=='full'))
for d in [0,10,20,40,55,65]:
    print('neutral left full / old / new',d,[(r['width'],r['thick']) for r in
        (base['neutral','L','full',d],base['neutral','L','short',d],new['neutral','L','short',d])])
    print('max L/R difference mm across poses',d,[max(abs(float(r[h])-float(new[k[0],'R','short',d][h])) for k,r in new.items() if k[1:]==('L','short',d)) for h in ('width','thick')])
