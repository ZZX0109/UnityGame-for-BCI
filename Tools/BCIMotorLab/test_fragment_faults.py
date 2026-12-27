"""Raw file transport errors must not become time-stamped signal losses."""
import json
from fractions import Fraction

import numpy as np
import pytest

from .clock_fixtures import limit_model
from .evaluate import decisions
from .ofner_gdf import EEG
from .protocol import decode
from .sources import recorded
from .synthetic import CHANNELS_32, SCHEMA


@pytest.fixture(scope="module", params=[250,512])
def stream(request):
    hz=request.param
    sim=hz==250
    # Finish a decision and its heartbeat. Leave two samples pending.
    count=277 if sim else 1090
    names=CHANNELS_32 if sim else EEG
    data=np.random.default_rng(1348).normal(size=(count+5,len(names)))
    def row(seq,first,last):
        return dict(session_id="fixture",schema=SCHEMA if sim else "neuralife.raw/1",
                    synthetic=sim,sequence=seq,first_sample=first,sample_rate_hz=hz,
                    channel_names=list(names),valid=[1]*(last-first),values_uv=data[first:last].tolist())
    return "synthetic" if sim else "recorded",limit_model(hz),row(0,0,count),row(1,count,count+5)


def damaged(row,fault):
    row=dict(row)
    if fault=="flag":
        row["valid"]=[1,0,1,1,0]
    else:
        row["values_uv"]=[list(x) for x in row["values_uv"]]
        row["values_uv"][1][0]=None
        row["valid"]=[1,1,1,0,1]
    return row


def packets(path,stream,tail,extra=""):
    origin,model,head,_=stream
    path.write_text(json.dumps(head)+"\n"+json.dumps(tail)+"\n"+extra)
    return decode(recorded(path,origin=origin),origin,model,session="test-only")


@pytest.mark.parametrize("fault",["flag","null"])
@pytest.mark.parametrize("field,value",[
    ("sequence",True),("sequence",None),("sequence",0),("sequence",2),("sequence","1"),
    ("first_sample",False),("first_sample",-1),("sample_rate_hz",None),
    ("sample_rate_hz","250"),("channel_names",[None]),("session_id","other"),
    ("valid",[1,0,1,1,2]),("valid",[0]),("values_uv",[]),
    ("channel_names",None),("valid",None),("values_uv",None),("sample_rate_hz",500),
    ("values_uv",[[{}]]),("values_uv",[[1],[1,2]]),("sequence",1.0),
])
def test_bad_fragment_before_sample(tmp_path,stream,fault,field,value):
    tail=damaged(stream[-1],fault)
    tail[field]=value
    emitted=[]
    with pytest.raises(ValueError):
        emitted.extend(packets(tmp_path/"raw.jsonl",stream,tail))
    assert emitted[-1]["tMs"]==(1100 if stream[2]["synthetic"] else 2125)
    assert sum(p["decision"] for p in emitted)==1
    assert not any(p["command"]=="STOP" for p in emitted)
    with pytest.raises(ValueError):
        decisions(emitted)


@pytest.mark.parametrize("fault",["flag","null"])
def test_valid_fragment_first_bad_sample_wins(tmp_path,stream,fault):
    tail=damaged(stream[-1],fault)
    # A broken line after a valid fault must never be fetched.
    rows=list(packets(tmp_path/"raw.jsonl",stream,tail,"{truncated"))
    stop=rows[-1]
    assert sum(p["command"]=="STOP" for p in rows)==1 and len(decisions(rows))==1
    assert stop["reason"]=="invalid_signal" and stop["quality"]=="lost"
    assert stop["tMs"]==round(Fraction((tail["first_sample"]+2)*1000,tail["sample_rate_hz"]))
    assert not stop["decision"] and stop["prediction"] is None and stop["score"] is None


def test_cli_never_writes_false_signal_loss(tmp_path,monkeypatch):
    import sys
    from .__main__ import main
    raw,out=tmp_path/"raw.jsonl",tmp_path/"intent.jsonl"
    base=dict(schema=SCHEMA,synthetic=True,session_id="fixture",first_sample=0,sequence=0,
              sample_rate_hz=250,channel_names=CHANNELS_32,values_uv=[[0]*32],valid=[1])
    tail=dict(base,sequence=True,first_sample=1,valid=[0])
    raw.write_text(json.dumps(base)+"\n"+json.dumps(tail)+"\n")
    monkeypatch.setattr(sys,"argv",["decoder","synthetic",str(out),"--input",str(raw)])
    with pytest.raises(ValueError):
        main()
    assert not out.exists()


@pytest.mark.parametrize("shift",[-1,1])
def test_clock_fault_precedes_payload_coercion(tmp_path,stream,shift):
    tail=damaged(stream[-1],"flag")
    tail["first_sample"]+=shift
    tail["values_uv"]=[[{}]]
    with pytest.raises(ValueError,match="clock or sequence"):
        list(packets(tmp_path/"raw.jsonl",stream,tail))


@pytest.mark.parametrize("field,value",[("session_id","  "),("session_id",True),("sequence",False)])
def test_bad_initial_header_never_opens_stream(tmp_path,stream,field,value):
    origin,model,head,_=stream
    path=tmp_path/"raw.jsonl"
    row=dict(head,**{field:value})
    path.write_text(json.dumps(row)+"\n")
    with pytest.raises(ValueError):
        next(decode(recorded(path,origin=origin),origin,model))


@pytest.mark.parametrize("token",[True,False,"0.25","NaN","1e400",10**400])
@pytest.mark.parametrize("index",[0,4])
def test_numeric_type_error_precedes_loss(tmp_path,stream,token,index):
    # A malformed cell on either side of a missing sample invalidates the
    # fragment. Casting a boolean or string to a number would hide that error.
    tail=damaged(stream[-1],"null")
    tail["values_uv"][index][-1]=token
    emitted=[]
    with pytest.raises(ValueError,match="malformed raw EEG arrays"):
        emitted.extend(packets(tmp_path/"raw.jsonl",stream,tail))
    assert sum(p["decision"] for p in emitted)==1
    assert not any(p["command"]=="STOP" for p in emitted)
