"""Read-only v1 session integrity check. No conversions to motor commands."""
import sys, math, json, hashlib
from pathlib import Path
from collections import Counter
def inspect(path,model):
    previous=-1
    counts=Counter()
    model=json.loads(Path(model).read_text())
    for line in path.open(encoding='utf-8-sig'):
        r=json.loads(line)
        assert r['version']==1
        x,y=r['target'],r['feedback']
        t=r['input']['time']
        assert math.isfinite(t) and previous<t
        previous=t
        counts['frames']+=1
        counts['source_'+r['input']['source']]+=1
        for key,channel in [('target',x),('feedback',y)]:
            if not channel['valid']:
                counts['invalid_'+key]+=1
                assert not channel.get('q')
            else:
                q=channel['q']
                assert len(q)==13 and all(a-1e-6<=v<=b+1e-6 for a,b,v in zip(model['lo'],model['hi'],q))
        assert len(y['zones'])==8
        contact=[]
        for z in y['zones']:
            if not z['valid']:
                assert z['state']=='missing'
            else:assert 0<=z['level']<=1
            counts[z['state']]+=1
            contact.append(z['valid'] and z['level']>0)
        if y['bilateral']:
            assert y['valid'] and contact[0] and contact[1]
            counts['bilateral_frames']+=1
    assert counts['frames']
    return dict(file=path.name,sha256=hashlib.sha256(path.read_bytes()).hexdigest(),**counts)
if __name__=='__main__':
    print(json.dumps([inspect(Path(f),sys.argv[1]) for f in sys.argv[2:]],indent=2))
