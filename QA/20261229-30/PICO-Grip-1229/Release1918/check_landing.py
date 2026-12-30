from pathlib import Path
import json,csv,math,hashlib,re,sys,statistics
root=Path(__file__).resolve().parents[1]
def read(p):return [json.loads(x) for x in p.read_text().splitlines()]
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def tilt(x):
 q=x['rotation']
 return math.degrees(math.acos(max(-1,min(1,1-2*(q['x']**2+q['z']**2)))))
def audit(path):
 case,run=path.name.rsplit('-',1)
 t=read(path/'trace.ndjson')
 e=read(path/'executor.ndjson')
 result=(path/'result.txt').read_text()
 raw=digest(path/'synthetic-pair.jsonl')
 opened=int(re.search(r' open=(\d+)',result)[1])
 first=next((r for r in t if r['bound']),None)
 release=next((r for r in t if first and r['frame']>first['frame'] and not r['bound']),None)
 if not first or not release:raise AssertionError(('missing binding or release',path,result))
 rebound=any(r['bound'] for r in t if r['frame']>release['frame'])
 if not result.endswith('result=ok') or rebound or not release['released'] or release['frame']<=opened:
  raise AssertionError(('unchanged screen',path,result))
 rb=max(t,key=lambda r:r['bodyPenetrationMm'])
 visible=max(t,key=lambda r:r['tablePenetrationMm'])
 near=[x for x in t if x['frame']>=opened and x['bound']]
 late=[x for x in t if not x['bound'] and x['frame']>=release['frame']]
 contact=[x for x in t if x['frame']>=first['frame'] and x['frame']<opened]
 def low(r):return (r['position']['y']+.355)*1000-44.5*math.sin(math.radians(tilt(r)))
 return dict(case=case,run=int(run),sha=raw,acquire=first['frame'],release=release['frame'],onset=opened+1,
  lagMs=round(1000*(release['frame']-opened-1)/72,3),normal=release['released'],reacquired=rebound,
  score=any(x['success'] for x in t),separation=next((x['frame'] for x in contact if not x['bound']),None),
  rigidMm=rb['bodyPenetrationMm'],rigidFrame=rb['frame'],rigidStep=rb['physicsStep'],
  renderMm=visible['tablePenetrationMm'],renderFrame=visible['frame'],heldMm=max(x['bodyPenetrationMm'] for x in t if x['bound']),
  releasedMm=max(x['bodyPenetrationMm'] for x in late),maxTiltBeforeOpen=max(tilt(x) for x in contact),
  maxTiltDuringOpen=max(tilt(x) for x in near),maxTiltAfter=max(tilt(x) for x in late),
  minBaseMm=min(map(low,t)),finalBaseMm=low(t[-1]),driveSkipped=sum(x.get('drive')=='opening' for x in t),
  peakLiftMm=max((x['position']['y']-first['position']['y'])*1000 for x in contact),gcMedian=statistics.median(x.get('editorFrameBytes',-1) for x in contact),
  orientationError=max(r['angleError'] for r in contact),physicsSamples=len({x['physicsStep'] for x in t}),
  commandReleased=any(x['terminal']=='Released' and x['object_id']==1 for x in e))
def output(folder,name,rows):
 with (folder/name).open('x',encoding='utf-8-sig',newline='') as f:
  w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
if __name__=='__main__':
 folder=root/sys.argv[1]
 for source in ('PicoGrip','Reference/PicoGrip'):
  directory=folder/'daily'/source
  if not directory.is_dir():continue
  rows=[audit(x.parent) for x in sorted(directory.glob('*/result.txt'))]
  for case in sorted({x['case'] for x in rows}):
   q=[x for x in rows if x['case']==case]
   print(source,case,len(q),*[round(max(r[k] for r in q),5) for k in ['rigidMm','renderMm','maxTiltDuringOpen','maxTiltAfter','lagMs','driveSkipped']])
  if '--save' in sys.argv:output(folder,source.split('/')[0]+'.csv',rows)
