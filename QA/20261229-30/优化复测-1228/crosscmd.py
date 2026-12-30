import csv,json,sys,pathlib
for a in sys.argv[1:]:
 p=next(pathlib.Path(a+'-operator').glob('input-Die-*/contacts-mesh.csv'))
 xs={int(d['step']):float(d['maxStraddleMm']) for d in csv.DictReader(p.open()) if float(d['maxStraddleMm'])>0}
 rows={d['step']:d['input']['rightHandControls20'][4:12] for line in (p.parent/'events.ndjson').open(encoding='utf-8-sig') if '"kind":"input"' in line and (d:=json.loads(line))}
 for step in [min(xs)-1,min(xs),max(xs,key=xs.get),max(xs)]:print(a,step,xs.get(step),*[round(v,3)for v in rows[step]])
