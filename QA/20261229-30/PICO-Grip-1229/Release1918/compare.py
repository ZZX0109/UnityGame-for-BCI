from check_landing import *
batch=root/sys.argv[1]
count=int(sys.argv[2])
assert (batch/'exit.txt').read_text().strip()=='0'
groups={}
summary=[]
compare=[]
for f in sorted((batch/'daily/PicoGrip').glob('*/result.txt')):
 d=f.parent
 old=batch/'daily/Reference/PicoGrip'/d.name
 a,b=audit(old),audit(d)
 case,idx=a['case'],a['run']
 assert b['sha']==a['sha']
 for folder,prior in ((d,False),(old,True)):
  t=read(folder/'trace.ndjson')
  assert all(x['protection'] and x['originalOpening']==prior for x in t)
  assert all(x['ccd']=='ContinuousSpeculative' for x in t)
  assert not any(x['success'] for x in t)
 order='AB' if (old/'result.txt').stat().st_mtime_ns < f.stat().st_mtime_ns else 'BA'
 assert order==('AB' if idx%2==1 else 'BA'),d
 if case not in ('TiltedRelease',):
  paths=[root/'pairs10/daily/PicoGrip'/d.name,root/'visualRelease/daily/PicoGrip'/(case+'-1')]
  orig=next(x for x in paths if x.exists())
  assert digest(orig/'synthetic-pair.jsonl')==a['sha'],d
 groups.setdefault(case,[]).append((a,b))
 compare.append(dict(case=case,trial=idx,order=order,sha=a['sha'],
 **{'A_'+k:v for k,v in a.items() if k not in ('case','run','sha')},
 **{'B_'+k:v for k,v in b.items() if k not in ('case','run','sha')}))
for case,rows in sorted(groups.items()):
 assert sorted(a['run'] for a,b in rows)==list(range(1,count+1))
 line=dict(case=case,pairs=count)
 for letter,arm in zip('AB',zip(*rows)):
  assert all(x['normal'] and x['commandReleased'] and not x['score'] and not x['reacquired'] for x in arm)
  for k in ('rigidMm','renderMm','maxTiltBeforeOpen','maxTiltDuringOpen','maxTiltAfter','lagMs','heldMm','releasedMm','finalBaseMm','peakLiftMm','driveSkipped','orientationError','gcMedian'):
   line[letter+'Max_'+k]=max(x[k] for x in arm)
   line[letter+'Median_'+k]=statistics.median(x[k] for x in arm)
  line[letter+'Min_peakLiftMm']=min(x['peakLiftMm'] for x in arm)
  line[letter+'Min_maxTiltBeforeOpen']=min(x['maxTiltBeforeOpen'] for x in arm)
  line[letter+'MaxAbs_endBaseMm']=max(abs(x['finalBaseMm']) for x in arm)
  line[letter+'Min_rigidMm']=min(x['rigidMm'] for x in arm)
 summary.append(line)
 print(case,count,*[f"{line['AMax_'+k]:.5f}->{line['BMax_'+k]:.5f}"for k in ('rigidMm','renderMm','maxTiltDuringOpen','lagMs')])
output(batch,'paired.csv',compare)
output(batch,'summary.csv',summary)
