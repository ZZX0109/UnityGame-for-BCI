"""Exercise unlabelled blocks. Run with Signal/python.exe -B -c ..."""
from worker import *
from collections import Counter
from statistics import median

def verify(folder):
    a=Analyzer(False);other=Analyzer(False);g=Generator(42); rows=[];raw=[]
    def block(amp=9,hz=10,flat=False):
        return dict(session='example',epoch=1,seq=a.seq,first=a.next,fs=250,units=a.units,source='Synthetic',channels=a.channels,valid=True,samples=g.block(a.next,amp,hz,flat=flat).tolist())
    for amp,command in [(9,'REST'),(5,'OPEN'),(2.7,'CLOSE'),(5,'OPEN')]:
        for k in range(20):
            b=block(amp);raw.append(b);row=slim(a.feed(b));rows.append(row)
            altered=slim(other.feed(dict(**b,label='wrong',preset='shuffled',event='fake')))
            assert all(row[key]==altered[key] for key in row if key!='ms')
        assert row['command']==command,row
    assert rows[8]['command']=='REJECT' and rows[9]['command']=='REST'
    for kind in ['FLAT','OVER','INVALID','GAP','BAND']:
        if kind=='BAND':
            a=Analyzer(False)
            for _ in range(9):a.feed(block(hz=16))
        b=block(hz=16 if kind=='BAND' else 10,flat=kind=='FLAT')
        if kind=='OVER':b['samples'][3][2]=150
        if kind=='INVALID':b['samples'][1][0]=np.nan
        if kind=='GAP':b.update(first=b['first']+25,seq=b['seq']+1)
        bad=a.feed(b);assert bad['reason']==kind,bad['reason']
        for _ in range(9):assert a.feed(block())['command']=='REJECT'
        if kind!='GAP':a.scope=Scope();a.view=None
        else:assert a.feed(block())['command']=='REST'
    try:a.feed(raw[0]);raise AssertionError('stale')
    except ValueError:pass
    folder.mkdir(exist_ok=True,parents=True)
    for name,data in [('raw',raw),('expected',rows)]:
        (folder/(name+'.ndjson')).write_text(''.join(dumps(x)+'\n' for x in data))
    (folder/'manifest.json').write_text(dumps(dict(version=VERSION,history=False,seed=42)))
    recompute(folder)
    for line,original in zip((folder/'recomputed.ndjson').read_text().splitlines(),rows,strict=True):
        rec=json.loads(line);assert all(original[k]==rec[k] for k in rec if k!='ms')
    print('synthetic',len(rows),[(x['command'],round(x['mu'],3)) for x in rows[19::20]],'label-invariance, reset, replay, recompute passed')

def check_history(path):
    a=Analyzer(True);gdf=a.sc.File(path,2,int(a.sc.gdf.FILENAME.fullmatch(path.name)[3]));rows=[]
    for i in range(0,len(gdf.data.T)-127,128):
        data=gdf.data.T[i:i+128]
        row=a.feed(dict(session='offline',epoch=2,seq=a.seq,first=i,fs=512,units=list(gdf.units),channels=a.channels,source='Ofner',valid=bool(np.isfinite(data).all()),samples=np.nan_to_num(data)))
        rows.append(slim(row))
    print(path.name,len(rows),Counter(x['command'] for x in rows),Counter(x['reason'] for x in rows),median(x['ms'] for x in rows))
