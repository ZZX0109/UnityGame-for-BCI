from pathlib import Path
import hashlib,csv,json,sys
root=Path(__file__).resolve().parents[1]
dest=root/sys.argv[1]
hashes=set();cases=[]
for ms in [0,30,50,65]:
 for i in [1,2,3]:
  p=dest/'daily'/'PicoGrip'/f'Band{ms}-{i}'
  h=hashlib.sha256((p/'synthetic-pair.jsonl').read_bytes()).hexdigest()
  hashes.add(h)
  t=[json.loads(x) for x in (p/'trace.ndjson').read_text().splitlines()]
  a={r['frame']:r for r in t}
  e=[json.loads(x) for x in (p/'executor.ndjson').read_text().splitlines()]
  commands=[(r['source_revision'],r['terminal']) for r in e if r['object_id']==1 and r['event_type']=='command' and r['terminal']!='None']
  first=next(r for r in t if r['bound'])
  assert first['frame']==33 and a[89]['bound']
  end=next((r for r in t if r['frame']>33 and not r['bound']),None)
  gaps=[a[k]['thumbMm'] for k in (90,91,92)]
  assert all(4<=g<5 for g in gaps)
  reattach=any(r['frame']>end['frame'] and r['bound'] for r in t)
  votes=sorted({r.get('scoredRevision',-1) for r in t if r['bound'] and r.get('scoredRevision',-1) in [90,91,92]})
  result=(p/'result.txt').read_text().split('result=')[-1]
  cases.append(dict(容错ms=ms,试次=i,输入SHA256=h,间隙最小mm=min(gaps),间隙最大mm=max(gaps),首持有=33,
    解绑=end['frame'],正常释放=end['released'],重新吸回=reattach,误报成功=any(r['success'] for r in t),
    持有期间弱帧计分次数=len(votes) if 'scoredRevision' in first else '未直接采集',执行器=commands,原始判定=result))
assert len(hashes)==1
with (dest/'weak.csv').open('x',encoding='utf-8-sig',newline='') as f:
 w=csv.DictWriter(f,fieldnames=cases[0]);w.writeheader();w.writerows(cases)
for ms in [0,30,50,65]:
 rs=[r for r in cases if r['容错ms']==ms]
 print(ms,[r['解绑'] for r in rs],rs[0]['执行器'],'reattach',sum(r['重新吸回'] for r in rs),'vote',rs[0]['持有期间弱帧计分次数'])
