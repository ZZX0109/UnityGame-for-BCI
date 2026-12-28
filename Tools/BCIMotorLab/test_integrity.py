"""Offline malformed heartbeats and terminal packets. No device or network."""
from dataclasses import replace
import json
import numpy as np
import pytest

from .evaluate import decisions, evaluate, read_stream
from .protocol import decode, external
from .sources import simulation
from .decoder import train_sim


@pytest.fixture(scope="module")
def model():
    return train_sim()


@pytest.fixture(scope="module")
def stream(model):
    return list(decode(simulation(8),"synthetic",model,session="offline"))


@pytest.mark.parametrize("index,change", [
    (0,dict(prediction="OPEN")), (1,dict(score=0)), (2,dict(reason="low_score")),
    (10,dict(reason="invented")), (11,dict(score=0.1234567)),
    (11,dict(score=True)), (11,dict(prediction=None)), (11,dict(reason="warmup")),
    (-1,dict(quality="lost")), (-1,dict(reason="duration")), (-1,dict(reason="flat_channel")),
    (-1,dict(reason="invalid_signal",quality="lost")), (-1,dict(score=0.5)),
    (-1,dict(prediction="REST")), (-1,dict(reason="")), (-1,dict(decision=True)),
    (-1,dict(tMs=8100)), (-1,dict(c3=[1]))])
def test_corrupt_raw_heartbeat_or_stop(stream,index,change):
    rows=list(stream)
    rows[index]=dict(rows[index],**change)
    with pytest.raises(ValueError):
        decisions(rows)


def test_loss_keeps_valid_prefix_and_no_terminal_prediction(model):
    blocks=list(simulation(8))
    for fault in ("invalid_signal","flat_channel"):
        damaged=[]
        for i,b in enumerate(blocks):
            valid,data=b.valid.copy(),b.data.copy()
            if i>=25:
                if fault=="invalid_signal":
                    valid[2]=False
                else:
                    data[:,0]=0
            damaged.append(replace(b,valid=valid,data=data))
        packets=list(decode(damaged,"synthetic",model,session="offline"))
        result=evaluate(packets)
        assert result["stop"]==fault and result["termination"]["status"]=="signal_loss"
        assert result["termination"]["time_ms"]==packets[-1]["tMs"]
        assert result["termination"]["quality"]=="lost"
        assert result["decision_count"]==sum(p["decision"] for p in packets)
        assert packets[-1]["score"] is None and packets[-1]["prediction"] is None


@pytest.mark.parametrize("field",["seq","session","score","command","quality"])
def test_ambiguous_json_fields_rejected(tmp_path,stream,field):
    out=tmp_path/"corrupt.jsonl"
    row=stream[0]
    out.write_text('{"'+field+'":null,'+json.dumps(row)[1:]+'\n')
    with pytest.raises(ValueError,match="duplicate"):
        read_stream(out)


@pytest.mark.parametrize("index,change",[(0,dict(score=.7)),(11,dict(score=.1)),(11,dict(prediction="bad")),
                                          (11,dict(reason="new")),(-1,dict(score=.7)),(-1,dict(decision=True))])
def test_external_stale_fields(stream,index,change):
    rows=[dict(p,origin="external") for p in stream]
    rows[index].update(change)
    with pytest.raises(ValueError):
        list(external(rows))



def test_stop_and_partial_final_blocks(model):
    for count in (1,2,24,25,26,49):
        source=list(simulation(8))[:2]
        blocks=[replace(b,data=b.data[:count-i*25],valid=b.valid[:count-i*25])
                for i,b in enumerate(source) if count>i*25]
        report=evaluate(list(decode(blocks,"synthetic",model)))
        assert report["termination"]==dict(status="ended",time_ms=101 if count==25 else count*4,quality="ok")
        assert report["decision_count"]==0 and report["label_coverage"] is None


def test_compact_external_heartbeat_and_explicit_loss(stream):
    rows=[dict(p,origin="external") for p in stream[:12]]
    beat=rows[-1]
    repeated=dict(beat,seq=12,tMs=1200)
    rows[-1]={k:v for k,v in beat.items() if k not in ("prediction","score","reason")}
    stop=dict(stream[-1],seq=13,tMs=1201,origin="external",quality="lost",reason="disconnected")
    assert list(external(rows+[repeated,stop]))[-1]==stop
    for change in (dict(reason=" "),dict(power=[0]),dict(reason=22),dict(quality="unknown")):
        with pytest.raises(ValueError):
            list(external(rows+[repeated,dict(stop,**change)]))


def test_long_stream_duration_boundary(stream):
    # Check the contractual upper limit without synthesizing a 10-minute signal.
    rows=list(stream[:-1])
    for i in range(len(rows),6000):
        rows.append(dict(rows[-1],tMs=i*100,seq=i,decision=i%2==0))
    stop=dict(stream[-1],tMs=600000,seq=6000,reason="duration")
    assert evaluate(rows+[stop])["termination"]["status"]=="limit"
    with pytest.raises(ValueError):
        decisions(rows+[dict(stop,reason="end")])


def test_recorded_clock_all_terminal_offsets():
    from .clock_fixtures import terminal_cases
    checked = 0
    for reason,n,rows in terminal_cases():
        assert decisions(rows)==[]
        if n%64==32:
            # A 1 ms shift to the other side of a tie cannot name another sample.
            other = n//64*125 + (62 if n//64%2 else 63)
            with pytest.raises(ValueError,match="STOP"):
                decisions(rows[:-1]+[dict(rows[-1],tMs=other)])
        checked += 1
    assert checked==384


def test_empty_sample_clock_cannot_end(stream):
    with pytest.raises(ValueError,match="STOP"):
        decisions([stream[0],dict(stream[-1],seq=1,tMs=1)])


@pytest.mark.parametrize("change",[
    dict(c3=None), dict(cz=[1]*24), dict(c4=[False]*25),
    dict(c3=[float("inf")]*25), dict(power=[0]*39), dict(power=[-1]*40),
])
def test_corrupt_scope_on_heartbeat(stream,change):
    rows = list(stream)
    rows[11] = dict(rows[11],c3=[0]*25,cz=[0]*25,c4=[0]*25,power=[0]*40)
    assert decisions(rows)==decisions(stream)
    rows[11].update(change)
    with pytest.raises(ValueError,match="scope"):
        decisions(rows)


@pytest.mark.parametrize("hz",[250,512])
def test_deadline_signal_priority(hz):
    from .clock_fixtures import limit_model, limit_stream
    model = limit_model(hz)
    for mode,reason in (("flat","flat_channel"),("invalid","invalid_signal"),("masked","invalid_signal"),("clean","duration")):
        rows = limit_stream(hz,model,mode)
        stop = rows[-1]
        assert stop["reason"]==reason and stop["command"]=="STOP"
        assert stop["tMs"]==600000 and stop["decision"] is False
        assert stop["prediction"] is None and stop["score"] is None
        result = evaluate(rows)
        assert result["termination"]==dict(status="limit" if mode=="clean" else "signal_loss",
                                            quality="ok" if mode=="clean" else "lost",time_ms=600000)
        assert result["decision_count"]==sum(p["decision"] for p in rows)
        for change in (dict(tMs=599999),dict(quality="lost" if mode=="clean" else "ok"),
                       dict(tMs=600001),dict(reason="end"),dict(score=0.1)):
            with pytest.raises(ValueError):
                decisions(rows[:-1]+[dict(stop,**change)])


@pytest.mark.parametrize("hz,block",[(250,25),(512,64)])
def test_fragmented_terminal_window(hz,block):
    from fractions import Fraction
    from .clock_fixtures import fragmented_tail, limit_model
    model = limit_model(hz)
    prefix = (hz if hz==250 else 2*hz)+block
    for tail in range(1,block):
        for mode,reason in (("flat","flat_channel"),("short","end"),("invalid","invalid_signal"),("nan","invalid_signal")):
            rows = fragmented_tail(hz,model,tail,mode,"whole")
            for split in ("cross","single"):
                assert fragmented_tail(hz,model,tail,mode,split)==rows
            stop = rows[-1]
            assert stop["reason"]==reason and stop["command"]=="STOP"
            sent = tail//2+1 if mode=="nan" else tail
            assert stop["tMs"]==round(Fraction((prefix+sent)*1000,hz))
            assert stop["quality"]==("ok" if mode=="short" else "lost")
            assert stop["prediction"] is None and stop["score"] is None and not stop["decision"]
            assert len(decisions(rows))==1 and rows[-2]["score"]==rows[-3]["score"]
            if mode=="flat" and tail==1:
                for stamp in (rows[-2]["tMs"]+1,stop["tMs"]+1):
                    with pytest.raises(ValueError,match="STOP"):
                        decisions(rows[:-1]+[dict(stop,tMs=stamp)])
