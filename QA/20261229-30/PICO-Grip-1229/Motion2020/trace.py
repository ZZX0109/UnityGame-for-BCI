from pathlib import Path
import csv,json,hashlib,sys,collections
root=Path(__file__).resolve().parents[1]
batch=root/sys.argv[1]
profileDir='ProbeCadence' if '--phase' in sys.argv else 'ProbeFirm'
index=collections.defaultdict(list)
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
for f in sorted((batch/'daily').rglob('executor.ndjson')):
 index[sha(f)].append(f)
# Recovery time is measured independently of the physical executor. Distinct
# windows may produce exactly the same accepted command trace. Match candidate
# profiles against the recorded configuration and audit the multiset per run.
def config(path):
 case=path.parent.name.rsplit('-',1)[0]
 ms=int(case[4:]) if case in ('Band0','Band30','Band50','Band65') else 50 if profileDir in path.parts or case=='SwitchFinger' else 0
 firm=profileDir in path.parts and 'Reference' not in path.parts and ms>0
 return ms,firm
want=collections.Counter((digest,*config(f))for digest,paths in index.items()for f in paths)
sessions={}
records=[]
for p in sorted((batch/'windows').glob('grip-*.jsonl')):
 assert p.name.startswith('grip-replay-')
 shaex=sha(p.with_suffix('.executor.ndjson'))
 with p.open(encoding='utf-8-sig')as fh:first=json.loads(next(fh))
 profile=(first['recoveryMs'],first['firmVessels'])
 matches=[m for m in index[shaex] if config(m)==profile]
 stream=p.stem.rsplit('-',1)[0]
 signature=(shaex,*profile)
 assert sessions.setdefault(stream,signature)==signature
 # Lift and Release share the same input. Ambiguous, byte-identical
 # command streams remain unassigned at trial level; verify the common profile.
 assert matches and len({(profileDir in f.parts,"Reference" in f.parts) for f in matches})==1,(p,matches)
 assert len({sha(f.with_name("synthetic-pair.jsonl"))for f in matches})==1,(p,matches)
 path=matches[0]
 arm='A' if 'Reference' in path.parts else 'B'
 group='Compare' if profileDir in path.parts else 'Default'
 case,trial=path.parent.name.rsplit('-',1)
 ms=int(case[4:]) if case in ('Band0','Band30','Band50','Band65') else 50 if group=='Compare' or case=='SwitchFinger' else 0
 firm=group=='Compare' and arm=='B' and ms>0
 expected=14000 if firm else 1200
 ex=[json.loads(x)for x in path.read_text(encoding='utf-8-sig').splitlines()]
 assert all(x['linear_spring_n_per_m']==expected for x in ex if x['event_type']=='physics_step')
 unique={}
 for x in map(json.loads,p.read_text(encoding='utf-8-sig').splitlines()):
  assert x['source']=='REPLAY' and x['task']=='Pour' and x['firmVessels']==firm and x['recoveryMs']==ms and x['protection']
  assert x['bits'].bit_count()==x['count']
  if not x['side'] and x['phase']=='sample':unique.setdefault(x['dyn'],x)
 values=sorted(unique.values(),key=lambda x:x['dyn'])
 onset=next((x for x in values if x.get('signal') in ('SlipExceeded','Partial','TrackingLost','SlipDropped','SupportLost','SessionLost','ConstraintLost','RecoveryTimeout','SupportWeak')),None)
 if onset is None:onset=next((x for x in values if x.get('signal')=='GraspReleased'),None)
 event=onset['signal'] if onset else 'no_sample_event'
 center=onset['received'] if onset else 0
 window=[x for x in values if abs(x['received']-center)<.500001] if onset else []
 records.append(dict(case=case if len(matches)==1 else '|'.join(m.parent.name for m in matches),trial=trial if len(matches)==1 else None,arm=arm,source='REPLAY',profile=group,ms=ms,firm=firm,k=expected,path=p.name,ex=shaex,
   samples=len(values),event=event,stamp=center if onset else None,before=sum(x['received']<center and x['fresh'] for x in window),
   after=sum(x['received']>center and x['fresh'] for x in window),missing=sum(x['count']<26 for x in window)))
assert set(index)==set(r['ex']for r in records),(len(index),len(records))
assert collections.Counter(sessions.values())==want,(len(sessions),sum(want.values()))
print('sessions',len(sessions),'windows',len(records),dict(collections.Counter((r['firm'],r['ms']) for r in records)))
with (batch/'trace-profiles.csv').open('x',encoding='utf-8-sig',newline='') as f:
 w=csv.DictWriter(f,fieldnames=records[0]);w.writeheader();w.writerows(records)
