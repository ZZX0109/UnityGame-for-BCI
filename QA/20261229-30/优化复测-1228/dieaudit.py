from pathlib import Path
import json,sys,csv
w=csv.writer(sys.stdout,lineterminator='\n')
w.writerow('run stepAtFirstPass angleAtFirstPass peakDeg stableMax endDeg stableEnd everPassed endPass stepsAfterFirstPass droppedAfterPass requests minGapMm'.split())
for run in sys.argv[1:]:
 p=max(Path(run+'-operator').glob('input-Die-*/events.ndjson'),key=lambda x:x.stat().st_size)
 a=[];skin=[]
 for line in p.open(encoding='utf-8-sig'):
  if '"kind":"training"' in line:a.append(json.loads(line))
  if '"kind":"skin"' in line and '"digit":0,' in line:
   d=json.loads(line)
   if d['valid']:skin.append(d['minimumFullSkinM']*1000)
 b=next((r for r in a if r['phase']=='Achieved'),{})
 z=a[-1]
 w.writerow([run,b.get('step'),round(b['angle'],4) if b else '',round(max(r['angle'] for r in a),4),max(r['stableSteps'] for r in a),round(z['angle'],4),z['stableSteps'],bool(b),z['stableSteps']==8 and z['top']==3 and z['angle']>=90,z['step']-b['step'] if b else '',any(r['phase']=='Dropped' for r in a if b and r['step']>b['step']),z['requests'],round(min(skin),4)])

