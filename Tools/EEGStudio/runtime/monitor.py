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
