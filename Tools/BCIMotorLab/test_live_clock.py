"""Generated 512 Hz data with an in-memory clock. No device or network."""
from unittest.mock import MagicMock
import json

import numpy as np
import pytest

from . import protocol
from .clock_fixtures import limit_model
from .ofner_gdf import EEG, FS
from .sources import Block, checked

NS = 1_000_000_000
PERIOD = NS // FS
BASE = 10**17
HEARTBEAT = 17 * 64


@pytest.fixture(scope="module")
def model():
    return limit_model(FS)


def blocks(previous=7, before=0, after=0, fault="flag"):
    count = HEARTBEAT+previous+7
    data = np.random.default_rng(1658).normal(size=(count,len(EEG)))
    flags = np.ones(count,bool)
    if fault=="masked":
        data = np.ma.array(data,mask=False)
        data[-5,-1] = np.ma.masked
    elif fault=="flag":
        flags[-5] = False
    elif fault=="nan":
        data[-5,0] = np.nan
    elif fault=="malformed":
        flags[-5] = False
        flags = np.ma.array(flags,mask=False)
        flags[-1] = np.ma.masked
    else:
        raise AssertionError(fault)
    start = 0
    ends = [*range(64,HEARTBEAT+1,64),HEARTBEAT+previous,count]
    for seq,end in enumerate(ends,1):
        shift = before if start==HEARTBEAT else after if start>HEARTBEAT else 0
        yield Block("live",seq,start,FS,tuple(EEG),"uV",data[start:end],flags[start:end],
                    device_ns=BASE+start*PERIOD+shift)
        start = end
    raise AssertionError("read beyond terminal block")


def packets(model,**kwargs):
    return protocol.decode(blocks(**kwargs),"live",model,session="fixture",show_scope=True)


@pytest.mark.parametrize("previous",[3,7,37])
@pytest.mark.parametrize("before,after",[
    (0,-PERIOD),                        # first timestamp equals previous final sample
    (1,-PERIOD+1),                      # same duplicate, inside the anchor tolerance
    (PERIOD//2+1,-PERIOD//2-1),         # overlap
    (-PERIOD//2-1,PERIOD//2+1),         # gap greater than one sample
    (PERIOD,0),(-PERIOD+1,2),           # anchor alone accepts both
    (0,PERIOD+1),(0,10**400)])
@pytest.mark.parametrize("fault",["flag","masked","nan"])
def test_drift_rejects_malformed_tail_before_loss(model,previous,before,after,fault):
    emitted=[]
    with pytest.raises(ValueError,match="acquisition clock"):
        emitted.extend(packets(model,previous=previous,before=before,after=after,fault=fault))
    assert emitted[-1]["tMs"]==2125 and not emitted[-1]["decision"]
    assert sum(p["decision"] for p in emitted)==1
    assert not any(p["command"]=="STOP" for p in emitted)


@pytest.mark.parametrize("previous",[1,7,37])
@pytest.mark.parametrize("before,after",[(0,0),(0,-PERIOD+1),(1,PERIOD),
                                         (-PERIOD+1,1),(PERIOD,1)])
def test_accepted_clock_jitter_preserves_first_fault(model,previous,before,after):
    ref=list(packets(model,previous=previous))
    assert ref[-1]["reason"]=="invalid_signal"
    assert ref[-1]["tMs"]==round((HEARTBEAT+previous+3)*1000/FS)
    assert list(packets(model,previous=previous,before=before,after=after,fault="masked"))==ref


def test_anchor_still_limits_cumulative_drift():
    # Each local transition stays within tolerance. The total drift does not.
    with pytest.raises(ValueError,match="acquisition clock"):
        list(checked(blocks(before=PERIOD//2,after=PERIOD+1),"live"))


@pytest.mark.parametrize("after",[-PERIOD,0])
def test_in_memory_publisher_never_confuses_clock_failure_and_stop(model,monkeypatch,after):
    stream=iter(blocks(after=after))
    now=BASE
    def iterator():
        nonlocal now
        for b in stream:
            now=b.device_ns+(len(b.data)-1)*PERIOD
            yield b
    transport=MagicMock()
    monkeypatch.setattr(protocol.socket,"socket",transport)
    monkeypatch.setattr(protocol.time,"monotonic_ns",lambda: now)
    if after:
        with pytest.raises(ValueError,match="acquisition clock"):
            protocol.publish_live(iterator(),model,"fixture")
    else:
        protocol.publish_live(iterator(),model,"fixture")
    sends=transport.return_value.__enter__.return_value.sendto.call_args_list
    rows=[json.loads(call.args[0]) for call in sends]
    assert sum(r["decision"] for r in rows)==1
    assert rows[17]["tMs"]==2125 and not rows[17]["decision"]
    assert len(rows)==(18 if after else 19)
    assert [p["reason"] for p in rows if p["command"]=="STOP"]==([] if after else ["invalid_signal"])
