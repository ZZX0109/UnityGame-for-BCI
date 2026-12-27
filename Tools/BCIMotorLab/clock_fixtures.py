"""Generated test streams only. No participant data or device access."""
from fractions import Fraction

import numpy as np

from .decoder import Model, TRAIN, fit_ofner, train_sim
from .ofner_gdf import EEG, FS, cut_run
from .protocol import decode
from .sources import Block, arrays
from .synthetic import CHANNELS_32


def terminal_cases():
    # Cross decoder block boundaries in the input reader as well. Include
    # half-ms ties both before and after an odd number of full 125 ms blocks.
    data = np.random.default_rng(1301).normal(size=(3*64,len(EEG)))
    for lost in (False,True):
        for n in range(1,len(data)+1):
            valid = np.ones(n,bool)
            valid[-1] = not lost
            source = arrays(data[:n],valid,FS,EEG,"recorded",size=37)
            rows = list(decode(source,"recorded",Model("M1",None),show_scope=True,session="test-only"))
            expected = round(Fraction(n*1000,FS)) + int(not lost and n%64==0)
            reason = "invalid_signal" if lost else "end"
            assert rows[-1]["reason"]==reason and rows[-1]["tMs"]==expected
            yield reason,n,rows


def limit_model(hz):
    if hz==250:
        return train_sim()
    # A separate random training fixture, never evidence of classifier performance.
    rng = np.random.default_rng(1710)
    cues = [(0,1540),(3*FS,1541),(6*FS,1542)]
    return fit_ofner({i:cut_run(rng.normal(size=(61,9*FS)),cues,i,{}) for i in TRAIN}, "tangent")


def limit_stream(hz,model,mode):
    """The final second first becomes fully flat at the exact deadline."""
    names = tuple(CHANNELS_32 if hz==250 else EEG)
    origin = "synthetic" if hz==250 else "recorded"
    rng = np.random.default_rng(1227)

    def blocks():
        for i in range(600):
            data = rng.normal(size=(hz,len(names)))
            valid = np.ones(hz,bool)
            if i==599:
                if mode!="clean":
                    data[:,0] = 0
                if mode=="invalid":
                    valid[-1] = False
                elif mode=="masked":
                    data = np.ma.array(data,mask=False)
                    data[-1,-1] = np.ma.masked
            yield Block(origin,i+1,i*hz,hz,names,"uV",data,valid)
        raise AssertionError("decoder read beyond deadline")

    return list(decode(blocks(),origin,model,session="test-only-limit"))


def fragmented_tail(hz,model,tail,mode,split):
    """Same samples with different transport boundaries, after one decision and one repeat."""
    names = tuple(CHANNELS_32 if hz==250 else EEG)
    origin = "synthetic" if hz==250 else "recorded"
    start = (hz if hz==250 else 2*hz) + (25 if hz==250 else 64)
    size = start+tail
    data = np.random.default_rng(1333).normal(size=(size,len(names)))
    valid = np.ones(size,bool)
    # A nonzero flat value catches accidental mixing of display and model units.
    data[-hz:,0] = 7
    if mode=="short":
        data[-hz,0] = 8
    elif mode=="invalid":
        valid[-1] = False
    elif mode=="nan":
        data[start+tail//2,0] = np.nan
    elif mode in ("power","flat_power"):
        data[start:,names.index("C4")] = 1e13
        if mode=="power":
            data[-hz,0] = 8
    elif mode in ("range","masked","bad_mask"):
        if mode=="range":
            data[start+tail//2,-1] = 1e16
        else:
            data = np.ma.array(data,mask=False)
            data[start+tail//2,-1] = np.ma.masked
        if mode=="bad_mask":
            valid = np.ma.array(valid,mask=False)
            valid[-1] = np.ma.masked
        else:
            valid[-1] = False
    elif mode!="flat":
        raise ValueError(mode)
    cuts = {"whole":(), "cross":(start-1,start+tail//2),
            "single":range(start,size)}[split]
    def blocks():
        first = 0
        for seq,end in enumerate((*cuts,size),1):
            yield Block(origin,seq,first,hz,names,"uV",data[first:end],valid[first:end])
            first = end
    return list(decode(blocks(),origin,model,show_scope=True,session="test-only-tail"))
