"""Loopback scope for Synthetic/eeg_simulator.py. No control output."""
import argparse
import json
import socket
import time
import numpy as np
from eeg_simulator import SCHEMA, CHANNELS_32


def analyze(samples, fs):
    # Calibrated only for the synthetic 10 Hz generator. No event inputs.
    n=len(samples)
    w=np.hanning(n)
    freq=np.fft.rfftfreq(n, 1/fs)
    a=np.abs(np.fft.rfft((samples-samples.mean(0))*w[:,None],axis=0))
    factor=np.full(len(a),2.)
    factor[0]=1
    if n%2==0:
        factor[-1]=1
    amp=factor[:,None]*a/w.sum()
    psd=factor[:,None]*a**2/(fs*(w@w))
    mu=np.sqrt(psd[(freq>=8)&(freq<13),0].sum()*fs/n)
    return ('REST' if mu>4.3 else 'OPEN' if mu>2.3 else 'CLOSE'),freq,amp,psd


class Scope:
    def __init__(self, seconds=1):
        self.seconds=seconds
        self.session=None
        self.retired=set()
        self.clock=None
        self.reject('WAITING')

    def reject(self, state):
        self.state=state
        self.history=np.empty((0,2))
        self.view=None
        self.last=None

    def ingest(self, p, now):
        try:
            if (not isinstance(now,(float,int)) or not np.isfinite(now) or now<0 or
                    self.clock is not None and now<self.clock):
                raise ValueError()
            play=p.get('playback_id',p['session_id'])
            if not isinstance(play,str) or not play:
                raise ValueError()
            names=p['channel_names']
            fs,seq,first=p['sample_rate_hz'],p['sequence'],p['first_sample']
            if (p['schema']!=SCHEMA or p['synthetic'] is not True or
                not isinstance(p['session_id'],str) or not p['session_id'] or
                any(type(v)!=int or v<0 for v in (seq,first,fs)) or not 100<=fs<=4096 or
                not isinstance(names,list) or len(set(names))!=len(names) or not set(names)<=set(CHANNELS_32)):
                raise ValueError()
            idx=[names.index(c) for c in ('C3','C4')]
            x=np.asarray(p['values_uv'])
            valid=p['valid']
            if (x.shape!=(len(valid),len(names)) or x.dtype.kind not in 'iuf' or
                not 0<len(x)<=fs or not np.isfinite(x).all() or
                abs(x).max()>=150 or any(type(v)!=int or v!=1 for v in valid)):
                raise ValueError()
            identity=(p['session_id'],fs,tuple(names),play)
            # Never restart from a delayed packet. Keep this watermark even
            # after invalid frames or disconnect have cleared the FFT window.
            if play in self.retired:
                return
            if self.session is not None and play==self.session[3]:
                if self.session!=identity or seq<self.next[0] or first<self.next[1]:
                    self.reject('REPLAY')
                    return
            elif self.session is not None:
                self.retired.add(self.session[3])
            self.clock=now
            if self.session is not None and (self.session!=identity or self.next!=(seq,first)
                    or self.last is None or not 0<=now-self.last<=.5):
                self.reject('GAP')
            self.session=identity
            self.next=(seq+1,first+len(x))
            self.last=now
            n=round(fs*self.seconds)
            self.history=np.concatenate((self.history,x[:,idx]))[-n:]
            if len(self.history)==n:
                if np.ptp(self.history[-fs//5:],axis=0).min()<=1 or self.history.std(0).min()<=1:
                    self.reject('FLAT')
                else:
                    self.view=analyze(self.history,fs)
                    self.state=self.view[0]
        except (ValueError,KeyError,TypeError,OverflowError):
            self.reject('INVALID')

    def expire(self, now):
        if self.last is not None and now-self.last>.5:
            self.reject('DISCONNECTED')


def paint(scope, fig, axes):
    for ax,label in zip(axes,['Voltage (uV)','Amplitude (uV)','PSD (uV²/Hz)']):
        ax.clear()
        ax.set_ylabel(label)
        ax.grid(alpha=.2)
    fig.suptitle('SYNTHETIC  /  C3 + C4     •     '+scope.state+'   /   illustrative 10 Hz rule')
    axes[0].set_xlabel('Time (s)')
    if len(scope.history):
        lines=axes[0].plot(np.arange(len(scope.history))/scope.session[1],scope.history)
        axes[0].legend(lines,['C3','C4'],loc='upper right')
    if scope.view:
        _,freq,a,p=scope.view
        for ax,values in zip(axes[1:],(a,p)):
            ax.plot(freq,values)
            ax.set_xlim(0,65)
            ax.set_xlabel('Frequency (Hz)')


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--snapshot')
    parser.add_argument('--port',type=int,default=9001)
    parser.add_argument('--window',type=float,choices=[.5,1.,1.5],default=1.)
    args=parser.parse_args()
    if args.snapshot:
        import matplotlib
        matplotlib.use('Agg')
    import matplotlib.pyplot as plt
    scope=Scope(args.window)
    fig,axes=plt.subplots(3,1,figsize=(9,7),layout='constrained')
    with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as sock:
        sock.bind(('127.0.0.1',args.port))
        sock.setblocking(False)
        deadline=time.monotonic()+20
        print('LISTENING',flush=True)
        while plt.fignum_exists(fig.number):
            for _ in range(128):
                try:
                    raw=sock.recv(65535)
                except BlockingIOError:
                    break
                try:
                    scope.ingest(json.loads(raw),time.monotonic())
                except (ValueError,RecursionError):
                    scope.reject('INVALID')
            scope.expire(time.monotonic())
            if args.snapshot:
                if scope.view:
                    paint(scope,fig,axes)
                    fig.savefig(args.snapshot)
                    print(scope.state)
                    return
                if time.monotonic()>deadline:
                    raise TimeoutError(scope.state)
                time.sleep(.02)
            else:
                paint(scope,fig,axes)
                plt.pause(.08)


if __name__=='__main__':
    main()
