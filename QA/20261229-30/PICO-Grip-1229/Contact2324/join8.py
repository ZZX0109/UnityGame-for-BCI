"""Map otherwise ambiguous diagnostics using serial prefix/result logs, the original parity of Once calls and per-file mismatches."""
from pathlib import Path
import sys, re, csv, hashlib,json,collections,math
b=Path(__file__).resolve().parent.parent/sys.argv[1]
def getcsv(f):
 with (b/(f+'.csv')).open(encoding='utf-8-sig') as stream:return list(csv.DictReader(stream))
def save(f,rows):
 with (b/(f+'.csv')).open('x',encoding='utf-8-sig',newline='') as stream:
  w=csv.DictWriter(stream,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
def read(f):return list(map(json.loads,f.read_text(encoding='utf-8-sig').splitlines()))
def h(f):return hashlib.sha256(f.read_bytes()).hexdigest()
assert (b/'base.txt').read_text(encoding='utf-8-sig').strip()=='df67beeeb68dedf63f0adcae677686088d35defc'
check=getcsv('check');events=getcsv('event-windows')
bySession=collections.defaultdict(list)
for row in events:bySession[row['session']].append(row)
byRun={(x['case'],int(x['trial']),x['arm']):x for x in check}
assert len(byRun)==len(check)==len(bySession)
current=None;order=collections.Counter()
records=[];sessions=set();trialset=set();recent=0
for i,line in enumerate((b/'unity.log').open(encoding='utf-8-sig',errors='replace'),1):
 line=line.strip()
 if line.startswith('[DailyGrip] prefix='):
  assert current is None
  current=Path(line.split('prefix=')[1]).name
  assert current not in sessions and current in bySession
  start=i;continue
 if not line.startswith('[PicoGrip] source=SYNTHETIC_REPLAY'):continue
 assert current
 name,trial=re.search(' case=([a-zA-Z0-9]+) run=([0-9]+) ',line).groups();trial=int(trial)
 study=check[0]['study']
 idx=order[name,trial];order[name,trial]+=1
 arm=('A' if (trial+idx)%2==1 else 'B') if study!='Default' else 'Default'
 key=(name,trial,arm)
 assert key not in trialset and idx<2
 trialset.add(key);stamp=byRun[key]
 root=b/'daily'
 if study!='Default':root=root/('Probe'+study)
 if arm=='A':root=root/'Reference'
 root=root/'PicoGrip'/(name+'-'+str(trial))
 f=root/'result.txt'
 assert f.read_text(encoding='utf-8-sig').strip()==line
 assert f.stat().st_mtime_ns>=recent, (current,name,trial)
 recent=f.stat().st_mtime_ns
 item=bySession[current]
 assert {x['hand']for x in item}=={'0','1'}
 assert {x['digest']for x in item}=={stamp['executor']} and h(root/'executor.ndjson')==stamp['executor']
 assert {x['case']for x in item}=={name},(key,item[0])
 trace=read(root/'trace.ndjson')
 mask={x['distalMask'] for x in trace}
 assert len(mask)==1
 mask=mask.pop()
 if study=='P8Edge':assert mask==(18 if arm=='B' else 0)
 amb=any('|'in x['match']for x in item)
 records.append(dict(session=current,beginLine=start,endLine=i,case=name,trial=trial,study=study,arm=arm,runInPair=idx+1,distalMask=mask,ambiguousDigest=amb,
   windows=len(set(x['file']for x in item)),digest=stamp['executor'],trace=h(root/'trace.ndjson'),result=f.relative_to(b).as_posix()))
 sessions.add(current);current=None
assert not current and sessions==set(bySession) and trialset==set(byRun)
assert set(order.values())==({1}if study=='Default'else {2})
print(study,len(sessions),'joined, ambiguous hash before',sum(x['ambiguousDigest']for x in records))
save('session-join',records)
if study!='P8Edge':sys.exit(0)
details=[]
for name,trial in order:
 tag=name+'-'+str(trial);parts=b/'daily/ProbeP8Edge'
 a,u=[read(f/'PicoGrip'/tag/'executor.ndjson')for f in (parts/'Reference',parts)]
 assert len(a)==len(u)
 changes=[]
 for x,y in zip(a,u):
  assert x.keys()==y.keys()
  diff=[k for k in x if x[k]!=y[k]]
  if not diff:continue
  assert x['terminal']==y['terminal']=='Released',(tag,x['record_sequence'],diff)
  changes.append((x,y,diff))
 details.append(dict(case=name,trial=trial,records=len(a),differentReleased=len(changes),
  first=changes[0][0]['record_sequence'] if changes else None,
  fields='|'.join(sorted({k for _,_,z in changes for k in z})),
  maxReleasePositionMm=max([math.dist(list(x['actual_position_m'].values()),list(y['actual_position_m'].values()))*1000 for x,y,_ in changes]or[0])))
save('executor-delta',details)
print(len(details),'pairs',sum(x['records'] for x in details),sum(x['differentReleased']for x in details),'release differences')