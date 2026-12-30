from pathlib import Path
import csv,sys,collections,struct
w=csv.writer(sys.stdout,lineterminator='\n')
w.writerow('run task phase uniqueRecords held bound lost detach retiredCollisionPairs minVertexMm minTableMm maxOverlapMm'.split())
for run in sys.argv[1:]:
 for p in sorted(Path(run+'-survey').glob('*.steps.csv')):
  groups=collections.defaultdict(dict)
  for row in csv.DictReader(p.open(encoding='utf-8-sig')):
   for phase in ['all',row['phase']]:groups[phase].setdefault(int(row['record']),[]).append(row)
  for phase,steps in groups.items():
   def count(k):return sum(any(r[k]=='True' for r in v)for v in steps.values())
   def limits(k,f=min):return f(float(r[k])for v in steps.values() for r in v if r.get(k))
   w.writerow([run,p.stem.split('.')[0],phase,len(steps),*[count(k) for k in ('owned','bound','supportLost','detachAboveTable','tablePairIgnored')],limits('vertexGapMm'),limits('tableGapMm'),limits('tableOverlapMm',max)])
  mesh=p.with_name(p.name.replace('.steps.csv','.skin-metres.bin'))
  if mesh.is_file():
   with mesh.open('rb') as f:
    actual=[]
    while h:=f.read(8):
     k,n=struct.unpack('<ii',h);actual.append(k)
     assert n>0 and len(f.read(12*n))==12*n
    assert actual==list(groups['all']), (mesh,len(actual),len(groups['all']))
    print(mesh,len(actual),'binary frames OK',file=sys.stderr)
