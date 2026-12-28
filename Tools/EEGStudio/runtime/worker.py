"""Local stdin/stdout worker. No reference events or actuator imports."""
from pathlib import Path
import hashlib, sys, os, time, json
os.environ['OPENBLAS_NUM_THREADS']='1'
os.environ['OMP_NUM_THREADS']='1'
import numpy as np
from eeg_simulator import SCHEMA, CHANNELS_32, _topography
from monitor import Scope, analyze

VERSION='studio-1.0'
WEIGHTS='4062746dad2b3e9a0eab0caf72675a69ef98420d7cbebd872a637d04afa6d263'
ROOT=Path(__file__).resolve().parent

def dumps(o):return json.dumps(o,separators=(',',':'),allow_nan=False)

class Generator:
    def __init__(self,seed):
        self.rng=np.random.default_rng(seed)
        self.ar=None
        self.phase=0.
    def block(self,first,amp=9,hz=10,noise=.35,line=0,flat=False,**_):
        rng=self.rng
        t=np.arange(first,first+25)/250
        c3 = _topography(CHANNELS_32, "C3", {"FC1": 0.68, "CP1": 0.72, "Cz": 0.45, "FC5": 0.25, "CP5": 0.28})
        c4 = _topography(CHANNELS_32, "C4", {"FC2": 0.68, "CP2": 0.72, "Cz": 0.45, "FC6": 0.25, "CP6": 0.28})
        occipital = _topography(CHANNELS_32, "Oz", {"O1": 0.85, "O2": 0.85, "Pz": 0.35, "P3": 0.25, "P4": 0.25})

        step=2*np.pi*hz/250
        signal=amp*np.sin(self.phase+np.arange(25)*step)[:,None]*c3
        self.phase=(self.phase+step*25)%(2*np.pi)
        for a,f,offset,space in [(4.5,20,.3,c3),(4,11,1.1,c4),(7,10.5,.5,occipital),(line,50,0,1)]:
            signal+=a*np.sin(t*2*np.pi*f+offset)[:,None]*space
        for row in signal:
            v=rng.normal(size=32)
            self.ar=v if self.ar is None else .96*self.ar+.28*v
            row+=noise*self.ar
        if flat:signal[:]=0
        return signal

def frozen():
    import signal_connector as sc
    from sklearn.preprocessing import StandardScaler
    from sklearn.linear_model import LogisticRegression
    from sklearn.pipeline import make_pipeline
    meta=json.loads((ROOT/'s02.json').read_text())
    with np.load(ROOT/'s02.npz',allow_pickle=False) as z:
        w,mu,scale,coef,b=[z[k] for k in ('w','mean','scale','coef','intercept')]
    if hashlib.sha256(b''.join(np.ascontiguousarray(a,dtype='<f8').tobytes() for a in (w,mu,scale,coef,b))).hexdigest()!=WEIGHTS or meta['classes']!=['CLOSE','OPEN','REST']:
        raise ValueError('S02 weights mismatch')
    norm=StandardScaler();norm.mean_=mu;norm.scale_=scale;norm.n_features_in_=len(mu)
    lr=LogisticRegression();lr.coef_=coef;lr.intercept_=b;lr.classes_=np.array(meta['classes']);lr.n_features_in_=len(mu)
    return sc,meta,sc.Decoder(('tangent',make_pipeline(norm,lr),w),ends=None,hop=128)

class Analyzer:
    def __init__(self,hist):
        self.hist=hist
        self.fs=512 if hist else 250
        self.n=self.fs*(2 if hist else 1)
        self.scope=Scope()
        self.next=0;self.seq=1;self.sid=None
        self.view=None
        if hist:
            self.sc,self.meta,self.decoder=frozen()
            self.channels=self.sc.CHANNELS;self.units=self.meta['units']
        else:self.channels=CHANNELS_32;self.units=['uV']*32
    def feed(self,b,ch=0):
        start=time.perf_counter();i=b['first'];k=b['seq'];fs=self.fs
        ident=(b['session'],b['epoch'])
        if self.sid not in (None,ident) or tuple(b['channels'])!=self.channels or b['units']!=self.units or b['fs']!=fs or b['source']!=('Ofner' if self.hist else 'Synthetic'):
            raise ValueError('SOURCE')
        self.sid=ident
        x=np.asarray(b['samples'],dtype=float);end=i+len(x)
        if x.shape!=(128 if self.hist else 25,len(self.channels)):raise ValueError('SHAPE')
        reason='';score=-1.;mu=-1.;cmd='REJECT';amp=[];values=[]
        if i<self.next or k<self.seq:raise ValueError('REPLAY')
        if (i,k)!=(self.next,self.seq):reason='GAP'
        if not b['valid'] or not np.isfinite(x).all():reason='INVALID'
        elif not self.hist and np.abs(x).max()>=150:reason='OVER'
        elif np.ptp(x[:,[self.channels.index('C3'),self.channels.index('C4')]],axis=0).min()==0:reason='FLAT'
        self.next=end;self.seq=k+1
        if reason:self.view=None;self.scope=Scope()
        else:
            self.view=x if self.view is None else np.concatenate((self.view,x))[-self.n:]
            values=self.view[:,ch].tolist()
        if self.hist:
            if end<self.n and not reason:reason='WAIT'
            part=self.sc.SignalBlock(x.T,i,k,fs,self.channels,tuple(self.units),'samples','gdf','historical',quality='ok' if reason in ('','WAIT') else reason)
            for _,label,s,state in self.decoder.feed(part):
                if state!='ok':reason=reason or 'WAIT'
                elif s<.60:reason='LOW';score=float(s)
                else:cmd=label;score=float(s)
        elif not reason:
            self.scope.ingest(dict(session_id=b['session'],sample_rate_hz=fs,sequence=k,first_sample=i,channel_names=list(self.channels),schema=SCHEMA,synthetic=True,values_uv=x,valid=[1]*len(x)),end/fs)
            if self.scope.view is None:
                reason='WAIT' if self.scope.state=='WAITING' else self.scope.state
                if reason!='WAIT':self.view=None;self.scope=Scope()
            else:
                _,freq,am,psd=self.scope.view
                mu=float(np.sqrt(psd[8:13,0].sum()))
                # Separate applicability gate: a narrow motor-band peak must dominate
                # competing 3..18 Hz peaks, with sufficient power above the floor.
                if not 8<=np.argmax(psd[3:19,0])+3<13 or mu<1.2 or psd[8:13,0].sum()<.48*psd[3:19,0].sum():
                    reason='BAND';self.scope=Scope();self.view=None
                else:cmd=self.scope.state
        if len(values)==self.n:
            spec=analyze(np.asarray(values)[:,None],fs)[2][:int(61*self.n/fs),0]
            amp=spec[::self.n//fs].tolist()
        return dict(session=b['session'],epoch=b['epoch'],seq=k,first=max(0,end-self.n),end=end,fs=fs,command=cmd,reason=reason,mu=mu,score=score,wave=values,spectrum=amp,channel=self.channels[ch],ms=(time.perf_counter()-start)*1000)

def slim(row):return {k:v for k,v in row.items() if k not in ('wave','spectrum')}

def recompute(folder):
    meta=json.loads((folder/'manifest.json').read_text(encoding='utf-8-sig'))
    if meta['version']!=VERSION:raise ValueError('VERSION')
    if (folder/'raw.sha256').exists():
        with (folder/'raw.ndjson').open('rb') as f:
            if hashlib.file_digest(f,'sha256').hexdigest()!=(folder/'raw.sha256').read_text():raise ValueError('RAW checksum')
    a=Analyzer(meta['history']);n=0
    with (folder/'raw.ndjson').open(encoding='utf8') as raw,(folder/'recomputed.ndjson').open('w',encoding='utf8') as dst:
        for line in raw:
            b=json.loads(line);row=a.feed(b);n+=1;print(dumps(slim(row)),file=dst)
    return dict(kind='done',end=n)

def run(init):
    if init.get('recalc'):return emit(recompute(Path(init['recalc'])))
    if init.get('example'):
        a=Analyzer(False)
        for line in sys.stdin:emit(slim(a.feed(json.loads(line))))
        return
    hist=init['history'];a=Analyzer(hist);gen=Generator(42);digest='';data=None
    if hist:
        path=Path(init['file']);match=a.sc.gdf.FILENAME.fullmatch(path.name)
        if not match or int(match[3]) not in (7,8,9,10):raise ValueError('S02 MI R07-10 GDF only')
        f=a.sc.File(path,2,int(match[3]));digest=f.sha256
        if list(f.units)!=a.units or digest in a.meta['train'].values():raise ValueError('GDF units/training split')
        data=f.data.T
    raw=dec=None
    if init.get('record'):
        dst=Path(init['record']);dst.mkdir(parents=True,exist_ok=True)
        config=(dst/'controls.ndjson').open('x',encoding='utf8')
        raw=(dst/'raw.ndjson').open('x',encoding='utf8',newline='\n');dec=(dst/'decisions.ndjson').open('x',encoding='utf8')
        (dst/'manifest.json').write_text(dumps(dict(version=VERSION,session=init['session'],epoch=init['epoch'],history=hist,build=init['build'],weights=WEIGHTS if hist else '',input_sha256=digest,seed=42,thresholds=[.60] if hist else [2.3,4.3])),encoding='utf8')
    emit(dict(kind='ready',channels=a.channels,fs=a.fs))
    h=hashlib.sha256()
    for line in sys.stdin:
        q=json.loads(line);i=a.next
        if hist and i+128>len(data):emit(dict(kind='eof'));break
        x=data[i:i+128] if hist else gen.block(i,**q)
        b=dict(source='Ofner' if hist else 'Synthetic',session=init['session'],epoch=init['epoch'],seq=a.seq,first=i,fs=a.fs,channels=a.channels,units=a.units,valid=bool(np.isfinite(x).all()),samples=np.nan_to_num(x).tolist())
        row=a.feed(b,q['ch']);row['kind']='row'
        if raw:
            h.update((dumps(b)+'\n').encode('utf8'))
            print(dumps(b),file=raw,flush=True);print(dumps(slim(row)),file=dec,flush=True)
            print(dumps(dict(seq=a.seq-1,settings=q)),file=config,flush=True)
        emit(row)
    if raw:(dst/'raw.sha256').write_text(h.hexdigest())

def emit(row):print(dumps(row),flush=True)
if __name__=='__main__':
    try:run(json.loads(sys.stdin.readline()))
    except Exception as exc:
        emit(dict(kind='error',reason=type(exc).__name__+': '+str(exc)[:150]));raise
