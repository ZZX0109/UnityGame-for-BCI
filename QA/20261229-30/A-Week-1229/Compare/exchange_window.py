"""Keep original 50 Hz traces and a compact paired +/- 0.5 second witness at first failure."""
from pathlib import Path
import csv,json,hashlib,sys
root=Path(__file__).resolve().parent
def write(x,rows):
 with x.open("x",encoding="utf-8-sig",newline='') as f:
  w=csv.writer(f);w.writerows(rows)
def read(run,case):
 d=root.parent/run/'pinch'/case
 points={};inputs={};events=[];prev=None;meta={}
 id=int(case.split('-')[1])
 hand=0 if case.endswith("Right") else 1
 for line in (d/'events.ndjson').open(encoding='utf-8-sig'):
  if '"kind":"input"' in line:
   x=json.loads(line); t=x['step'];p=x['input'].copy();p.pop('savedAtUtc',None)
   inputs[t]=p;meta[t]=(x['fixedS'],x['receivedS'],x['render'])
  elif '"kind":"skin"' in line and f'"id":{id},' in line and f'"hand":{hand},' in line:
   x=json.loads(line);t=x['step']
   if x['state']!=prev:events.append((t,x['state']));prev=x['state']
   points.setdefault(t,[]).append(x)
 assert points and meta
 idx={}
 if (d/'index.ndjson').exists():
  for x in map(json.loads,(d/'index.ndjson').open(encoding='utf-8-sig')):
   idx.setdefault(x['physicsStep'],[]).append(x['hand']+' '+x['phase']+' '+x['reason'])
 return dict(path=d,steps=points,inputs=inputs,transitions=events,meta=meta,index=idx)
def window(run,data,center,dest):
 d=data['path'];pts=data['steps'];meta=data['meta']
 dt0=meta[center][0];rows=[['步','相对物理秒','接收秒','渲染帧','状态','接手支撑位','接手已绑定','拒绝','拇mm','食mm','中mm','环mm','小mm','整手mm','索引']]
 for t,values in pts.items():
  ts,received,frame=meta[t]
  if abs(ts-dt0)>.500001:continue
  x=values[0];assert sorted(v['digit']for v in values)==[0,1,2,3,4]
  rows.append([t,round(ts-dt0,6),received,frame,x['state'],x['mask'],x['held'],x['refusal'],*[round(p['gap']*1000,5)for p in sorted(values,key=lambda z:z['digit'])],round(x['minimumFullSkinM']*1000,5),'/'.join(data['index'].get(t,[]))])
 write(dest/(run+'.csv'),rows)
 return dict(path=str(d),sha256=hashlib.sha256((d/'events.ndjson').read_bytes()).hexdigest(),center=center,observed=[rows[1][1],rows[-1][1]],count=len(rows)-1,transitions=data['transitions'])
def report(case,ref,cur,after=False):
 dest=root/(case+'-'+cur);dest.mkdir(exist_ok=False)
 a,b=read(ref,case),read(cur,case)
 first=next((t for t in sorted(a['inputs'].keys()&b['inputs'].keys()) if a['inputs'][t]!=b['inputs'][t]),None)
 def trigger(d):
  if '406' in case:
   return next(t+1 for t,v in d['transitions'] if v=='Separating')
  # Align the first return to Released after a temporary Placed with the same number of steps in the reference.
  return next(t for t,v in d['transitions']if v=='Released')
 ca=trigger(a);cb=trigger(b)
 if '407' in case:
  f=ca if after else cb
  origin=a if after else b
  placed=next(t for t,v in origin['transitions'] if v=='Placed' and t>f)
  n=next(t for t,v in origin['transitions']if v=='Released' and t>placed)-f
  ca+=n;cb+=n
 out=dict(case=case,firstInputDifference=first,delta={} if first==None else {k:[a['inputs'][first][k],v] for k,v in b['inputs'][first].items()if a['inputs'][first].get(k)!=v},before=window(ref,a,ca,dest),after=window(cur,b,cb,dest))
 (dest/'summary.json').write_text(json.dumps(out,ensure_ascii=False,indent=2),encoding='utf8')
 print(case,first,ca,cb,out['after']['observed'],out['after']['transitions'][-7:])
if __name__=='__main__':
 for case in ['exchange-406-Left','exchange-407-Right']:
  report(case,sys.argv[1],sys.argv[2],sys.argv[1]=='repeat12')
