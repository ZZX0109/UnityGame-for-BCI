"""CSV rows and JSONL fragments must agree up to the first terminal event."""
import json
from fractions import Fraction

import numpy as np
import pytest

from .clock_fixtures import limit_model
from .evaluate import decisions
from .ofner_gdf import EEG
from .protocol import decode
from .sources import SCHEMA, checked, recorded
from .synthetic import CHANNELS_32


@pytest.fixture(scope="module", params=[250,512])
def spec(request):
    hz = request.param
    origin = "synthetic" if hz == 250 else "recorded"
    return hz, origin, limit_model(hz), list(CHANNELS_32 if hz == 250 else EEG)


def files(tmp_path, spec, mode, suffix=b""):
    hz, origin, _, names = spec
    base, step = (275,25) if hz == 250 else (1088,64)
    n = base + (step if mode=="flat" else 5)
    samples = np.random.default_rng(1406).integers(-25,25,(n,len(names))).tolist()
    valid = [1]*n
    if mode=="flat":
        for row in samples[-hz:]:
            row[0] = 7
    elif mode=="flag":
        valid[-1] = 0
    elif mode=="missing":
        samples[-1][2] = None
    csv_file, raw_file = tmp_path/"data.csv", tmp_path/"data.jsonl"
    lines = ["time_s,valid,"+",".join(names)]
    for i,row in enumerate(samples):
        values = ",".join("" if v is None else str(v) for v in row)
        lines.append(f"{i/hz:.12f},{valid[i]},{values}")
    csv_file.write_bytes(("\r\n".join(lines)+"\r\n").encode("utf-8-sig")+suffix)
    chunks = []
    for seq,(first,last) in enumerate(((0,base-1),(base-1,n-1),(n-1,n))):
        chunks.append(json.dumps(dict(schema=SCHEMA if hz==250 else "neuralife.raw/1",
                    synthetic=origin=="synthetic",session_id="fixture",sequence=seq,
                    first_sample=first,sample_rate_hz=hz,channel_names=names,
                    valid=valid[first:last],values_uv=samples[first:last])))
    raw_file.write_bytes(("\n".join(chunks)+"\n").encode("utf-8-sig")+suffix)
    return csv_file,raw_file,n


def replay(path,spec):
    hz,origin,model,_ = spec
    return list(decode(recorded(path,hz=hz,origin=origin),origin,model,
                       session="csv-test",show_scope=True))


@pytest.mark.parametrize("mode",["flag","missing","flat"])
@pytest.mark.parametrize("suffix",[b"",b"broken,row\n",b"\xff\n"])
def test_fault_before_trailing_corruption(tmp_path,spec,mode,suffix):
    csv_file,raw_file,n = files(tmp_path,spec,mode,suffix)
    rows = replay(csv_file,spec)
    assert rows==replay(raw_file,spec)
    stop = rows[-1]
    assert len(decisions(rows))==1 and stop["command"]=="STOP" and stop["quality"]=="lost"
    assert stop["reason"]==("flat_channel" if mode=="flat" else "invalid_signal")
    assert stop["tMs"]==round(Fraction(n*1000,spec[0]))
    assert stop["prediction"] is None and stop["score"] is None and not stop["decision"]


@pytest.mark.parametrize("fault",["time","mask","short","extra","number","unclosed"])
def test_invalid_row_beats_sample_flag(tmp_path,spec,fault):
    csv_file,_,_=files(tmp_path,spec,"flag")
    lines=csv_file.read_text(encoding="utf-8-sig").splitlines()
    row=lines.pop().split(",")
    if fault=="time": row[0]="0"
    if fault=="mask": row[1]="2"
    if fault=="short": row.pop()
    if fault=="extra": row.append("0")
    if fault=="number": row[-1]="broken"
    if fault=="unclosed": row[-1]='"0'
    csv_file.write_text("\n".join(lines+[",".join(row)]))
    with pytest.raises(ValueError):
        replay(csv_file,spec)


def test_clean_csv_matches_fragments_without_full_file_buffer(tmp_path,spec):
    csv_file,raw_file,n=files(tmp_path,spec,"clean")
    assert replay(csv_file,spec)==replay(raw_file,spec)
    hz,origin,_,_=spec
    blocks=list(checked(recorded(csv_file,hz=hz,origin=origin),origin))
    step=25 if hz==250 else 64
    assert all(len(b.data)==step for b in blocks[:-1])
    assert blocks[-1].stop==n and len(blocks[-1].data)==5


@pytest.mark.parametrize("ext",["csv","jsonl"])
def test_corruption_before_stop_is_not_ignored(tmp_path,spec,ext):
    paths=files(tmp_path,spec,"clean",b"\xff\n")
    with pytest.raises(ValueError):
        replay(paths[0 if ext=="csv" else 1],spec)


def test_direct_reader_keeps_contiguous_samples_after_loss(tmp_path,spec):
    hz,origin,_,names=spec
    path,_,n=files(tmp_path,spec,"missing")
    with path.open("a", encoding="utf-8") as f:
        f.write(f"{n/hz:.12f},1"+",1"*len(names)+"\n")
    blocks=list(checked(recorded(path,hz=hz,origin=origin),origin))
    assert blocks[-2].stop==n and np.isnan(blocks[-2].data[-1,2])
    assert blocks[-1].first==n and blocks[-1].stop==n+1
    assert replay(path,spec)[-1]["reason"]=="invalid_signal"


def test_csv_deadline_does_not_request_next_row(spec):
    from .sources import _raw_csv
    hz,origin,model,names=spec
    rng=np.random.default_rng(1406)
    second=[",1,"+",".join(map(str,row))+"\n" for row in rng.integers(-50,50,(hz,len(names)))]

    def lines():
        yield "time_s,valid,"+",".join(names)+"\n"
        for i in range(hz*600):
            yield str(i/hz)+second[i%hz]
        raise AssertionError("read past the last allowed sample")

    stop=None
    for packet in decode(_raw_csv(lines(),hz,origin),origin,model,session="csv-deadline"):
        stop=packet
    assert stop["tMs"]==600000 and stop["command"]=="STOP" and stop["reason"]=="duration"
