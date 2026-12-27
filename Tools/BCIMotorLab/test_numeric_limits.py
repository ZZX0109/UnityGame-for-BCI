"""Extreme values use generated fixtures only, never a physiological threshold."""
import json
from fractions import Fraction

import numpy as np
import pytest

from .decoder import Model
from .evaluate import decisions
from .ofner_gdf import EEG
from .protocol import decode, encode
from .sources import arrays, recorded
from .synthetic import CHANNELS_32


def fixture(hz,unit):
    sim=hz==250
    return ("synthetic" if sim else "recorded", tuple(CHANNELS_32 if sim else EEG),
            Model("sim32" if sim else "M1",None,native=unit if unit.startswith("GDF:") else None))


def run(hz,unit,values,valid,size,show):
    origin,names,model=fixture(hz,unit)
    blocks=arrays(values,valid,hz,names,origin,unit=unit,size=size)
    with np.errstate(over="raise",invalid="raise"):
        rows=list(decode(blocks,origin,model,show_scope=show,session="fixture"))
    assert all(json.loads(encode(row))==row for row in rows)
    assert decisions(rows)==[]
    return rows


def stopped(rows,hz,count):
    stop=rows[-1]
    assert stop["reason"]=="invalid_signal" and stop["quality"]=="lost"
    assert stop["command"]=="STOP" and not stop["decision"]
    assert stop["tMs"]==round(Fraction(count*1000,hz))
    assert stop["prediction"] is None and stop["score"] is None
    assert not any(key in stop for key in ("c3","c4","cz","power"))


@pytest.mark.parametrize("hz,unit",[(250,"V"),(250,"uV"),(512,"V"),(512,"uV"),(512,"GDF:0"),(512,"GDF:512")])
@pytest.mark.parametrize("value",[1.,-1.,1e285,"max"])
@pytest.mark.parametrize("late",["none","invalid","earlier"])
def test_extreme_tail_precedence(hz,unit,value,late):
    _,names,_=fixture(hz,unit)
    step=25 if hz==250 else 64
    n=step+5
    data=np.ones((n,len(names)))
    valid=np.ones(n,bool)
    if value=="max":
        data[-3,0]=np.finfo(float).max
    else:
        data[-3,names.index("C3") if value>0 else -1]=value*(1e10 if unit=="V" else 1e16)
    if late!="none":
        valid[-1 if late=="invalid" else -4]=False
    for show in (True,False):
        for size in (n,step-1,1):
            stopped(run(hz,unit,data,valid,size,show),hz,n-(3 if late=="earlier" else 2))


@pytest.mark.parametrize("hz,unit",[(250,"V"),(250,"uV"),(512,"V"),(512,"uV"),(512,"GDF:512")])
def test_nearest_in_range_sample(hz,unit):
    _,names,_=fixture(hz,unit)
    step=25 if hz==250 else 64
    data=np.ones((step,len(names)))
    data[-1,names.index("C3")]=np.nextafter(1e10 if unit=="V" else 1e16,0.)
    rows=run(hz,unit,data,np.ones(step,bool),step,True)
    assert rows[-1]["reason"]=="end" and 0<rows[-2]["c3"][-1]<1e16


@pytest.mark.parametrize("hz",[250,512])
def test_spectrum_overflow_before_inference(hz):
    _,names,_=fixture(hz,"uV")
    data=np.random.default_rng(1502).normal(size=(hz,len(names)))
    data[:,names.index("C4")]=1e10*np.sin(2*np.pi*10*np.arange(hz)/hz)
    for show in (False,True):
        stopped(run(hz,"uV",data,np.ones(hz,bool),37,show),hz,hz)


@pytest.mark.parametrize("hz",[250,512])
def test_csv_stops_before_next_malformed_line(tmp_path,hz):
    origin,names,model=fixture(hz,"uV")
    path=tmp_path/"extreme.csv"
    path.write_text("time_s,valid,"+",".join(names)+"\n0,1,"+",".join(["1"]*(len(names)-1)+["-1e16"])+"\nbad\n")
    stopped(list(decode(recorded(path,hz=hz,origin=origin),origin,model)),hz,1)


@pytest.mark.parametrize("hz,tail",[(250,12),(512,32)])
def test_final_spectrum_after_fragmented_heartbeat(hz,tail):
    from .clock_fixtures import fragmented_tail, limit_model
    model=limit_model(hz)
    for mode in ("power","flat_power"):
        whole=fragmented_tail(hz,model,tail,mode,"whole")
        for split in ("cross","single"):
            assert whole==fragmented_tail(hz,model,tail,mode,split)
        assert len(decisions(whole))==1 and not whole[-2]["decision"]
        if mode=="power":
            stopped(whole,hz,(275 if hz==250 else 1088)+tail)
        else:
            assert whole[-1]["reason"]=="flat_channel"
