"""Run with B snapshot, matched A result and independent A fixture, in a new evidence directory."""
import sys,shutil,csv,time,json,hashlib,statistics
from pathlib import Path
from viewer06 import view
s,t,f=map(Path,sys.argv[1:])
def score():
    raw=(s/'events.ndjson').read_bytes()
    return hashlib.sha256(raw+(s/'motion.ndjson').read_bytes()).hexdigest(),[(r['trial'],r['reason'],r['outcome'],r['t_us']) for r in map(json.loads,raw.splitlines()) if r['original_name']=='End']
ref=score()
for enabled in [False,True]:
    ms=[]
    for j in range(3):
        start=time.perf_counter()
        if enabled: view(s,t,f)
        assert score()==ref
        ms.append(1000*(time.perf_counter()-start))
    print('read-only',enabled,'offline median ms',statistics.median(ms),'host',ref)
bad=Path('viewerNeg')
bad.mkdir()
for name in ('missing','changed','duplicate','version','source'):
    path=bad/name/t.name
    shutil.copytree(t,path)
    m=path/'manifest.json'
    obj=json.loads(m.read_bytes())
    if name=='changed':
        with (path/'metrics.csv').open('a') as out:out.write('bad')
    if name=='version':obj['schema']='r3/0'
    if name=='source':obj['input_batch_id']='wrong'
    if name=='duplicate':obj['files'].append(obj['files'][0])
    if name=='missing': (path/'quality.json').rename(path/'quality.bak')
    m.write_text(json.dumps(obj))
    try:view(s,path)
    except (ValueError,FileNotFoundError) as e:print('PASS reject',name,str(e)[:85])
    else:raise ValueError(name)
assert ref==score()
