"""Short generated windows only. The live case is an in-memory Block."""
from dataclasses import replace
from fractions import Fraction

import numpy as np
import pytest

from .decoder import Model
from .ofner_gdf import EEG
from .protocol import decode
from .sources import Block, arrays, recorded
from .synthetic import CHANNELS_32


@pytest.fixture(params=["synthetic","recorded","live"])
def stream(request):
    origin=request.param
    sim=origin=="synthetic"
    hz,names,step=(250,CHANNELS_32,25) if sim else (512,EEG,64)
    model=Model("sim32" if sim else "M1",None)
    data=np.random.default_rng(1559).normal(size=(step+7,len(names)))
    flags=np.ones(len(data),dtype=np.uint8)
    def run(x,valid,*,size=0):
        if size:
            blocks=arrays(x,valid,hz,names,origin,size=size)
        else:
            blocks=[Block(origin,1,0,hz,tuple(names),"uV",x,valid)]
        if origin=="live":
            blocks=(replace(b,device_ns=round(b.first*1e9/hz)) for b in blocks)
        return list(decode(blocks,origin,model,show_scope=True,session="fixture"))
    return data,flags,hz,step,run


@pytest.mark.parametrize("kind",[bool,np.uint8,np.int32,np.float32,np.float64])
def test_binary_masks_remain_compatible(stream,kind):
    data,flags,hz,step,run=stream
    flags[-3]=0
    expected=run(data,flags)
    assert expected[-1]["reason"]=="invalid_signal"
    assert expected[-1]["tMs"]==round(Fraction((step+5)*1000,hz))
    assert run(data,flags.astype(kind),size=step-1)==expected


@pytest.mark.parametrize("size",[0,1,17])
@pytest.mark.parametrize("offset",[0,2,5])
def test_masked_measurement_matches_missing_cell(stream,size,offset):
    data,flags,hz,step,run=stream
    flags[-3]=0
    x=np.ma.array(data,mask=False)
    x[step+offset,-1]=np.ma.masked
    # A hidden finite sentinel must never appear as a genuine measurement.
    reference=data.copy()
    reference[step+offset,-1]=np.nan
    expected=run(reference,flags)
    assert run(x,flags,size=size)==expected
    assert expected[-1]["tMs"]==round(Fraction((step+min(offset,4)+1)*1000,hz))


@pytest.mark.parametrize("size",[0,64])
@pytest.mark.parametrize("index",[1,5])
def test_unknown_validity_is_not_a_sample_loss(stream,size,index):
    data,flags,hz,step,run=stream
    data[step+2,0]=np.nan
    flags=np.ma.array(flags,mask=False)
    flags[step+index]=np.ma.masked
    with pytest.raises(ValueError):
        run(data,flags,size=size)
    if index>2:
        # In a later fragment the malformed flag cannot change a prior STOP.
        stop=run(data,flags,size=1)[-1]
        assert stop["reason"]=="invalid_signal" and stop["tMs"]==round(Fraction((step+3)*1000,hz))


@pytest.mark.parametrize("field,kind",[("valid",complex),("valid","timedelta64[s]"),("valid",object),
        ("data",bool),("data",complex),("data","U32"),("data","timedelta64[s]")])
def test_invalid_numeric_types_do_not_reach_decoder(stream,field,kind):
    data,flags,_,_,run=stream
    flags[-1]=0
    if field=="valid":
        flags=flags.astype(kind)
    else:
        data=np.ones(data.shape,dtype=kind)
    for size in (0,17):
        with pytest.raises(ValueError):
            run(data,flags,size=size)


@pytest.mark.parametrize("field,kind",[("valid",complex),("valid","timedelta64[s]"),
                                      ("signal_uv",complex),("signal_uv",bool),("signal_uv","U4")])
def test_invalid_npz_type_precedes_missing_sample(tmp_path,field,kind):
    path=tmp_path/"generated.npz"
    fields=dict(signal_uv=np.ones((7,32)),valid=np.ones(7))
    fields["valid"][1]=0
    fields[field]=fields[field].astype(kind)
    np.savez(path,**fields,channels=CHANNELS_32,sample_rate_hz=250)
    with pytest.raises(ValueError):
        list(decode(recorded(path,origin="synthetic"),"synthetic",Model("sim32",None)))


@pytest.mark.parametrize("hz,tail",[(250,12),(512,32)])
def test_missing_flag_and_electrode_after_heartbeat(hz,tail):
    from .clock_fixtures import fragmented_tail, limit_model
    from .evaluate import decisions
    model=limit_model(hz)
    expected=fragmented_tail(hz,model,tail,"nan","whole")
    assert expected[-1]["reason"]=="invalid_signal" and expected[-1]["tMs"]==(1128 if hz==250 else 2158)
    assert len(decisions(expected))==1 and not expected[-2]["decision"]
    for split in ("whole","cross","single"):
        assert fragmented_tail(hz,model,tail,"masked",split)==expected
    # The malformed flag is after the masked electrode. It invalidates the
    # current block, but must not be fetched if it belongs to a later block.
    for split in ("whole","cross"):
        with pytest.raises(ValueError,match="invalid stream"):
            fragmented_tail(hz,model,tail,"bad_mask",split)
    assert fragmented_tail(hz,model,tail,"bad_mask","single")==expected
