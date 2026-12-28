from dataclasses import replace
import json

import numpy as np
import pytest

from .sources import checked, recorded, simulation, SCHEMA, canonical


def test_file_round_trip(tmp_path):
    b = next(simulation())
    a = tmp_path / "eeg.npz"
    np.savez(a, channels=b.names, sample_rate_hz=b.hz, signal_uv=b.data, valid=b.valid)
    c = tmp_path / "eeg.csv"
    np.savetxt(c, np.c_[np.arange(25)/250, b.valid, b.data], fmt=["%.9f", "%d"]+["%.9f"]*32,
               delimiter=",", header="time_s,valid,"+",".join(b.names), comments="")
    j = tmp_path / "eeg.jsonl"
    j.write_text(json.dumps(dict(schema=SCHEMA, synthetic=True, sequence=0, session_id="test",
                                 sample_rate_hz=250, first_sample=0, channel_names=b.names,
                                 valid=b.valid.tolist(), values_uv=b.data.tolist())))
    for path in (a, c, j):
        result, = checked(recorded(path, hz=250, origin="synthetic"), "synthetic")
        np.testing.assert_allclose(result.data, b.data, atol=1e-8)
        assert result.names == b.names and result.unit == "uV"
    with pytest.raises(ValueError):
        list(recorded(j))
    c.write_text(c.read_text().replace("0.004000000,", "0.000000000,", 1))
    with pytest.raises(ValueError):
        list(recorded(c, hz=250))


def test_edf(tmp_path):
    from pyedflib import highlevel as edf
    path = tmp_path / "test.edf"
    headers = edf.make_signal_headers(["C3", "Cz", "C4"], sample_frequency=250)
    x = np.tile(np.arange(250) % 100, (3, 1))
    edf.write_edf(str(path), x, headers)
    blocks = list(checked(recorded(path), "recorded"))
    assert blocks[-1].stop == 250 and blocks[0].unit == "V"
    np.testing.assert_allclose(blocks[0].data[-1], 63e-6, atol=1e-6)


@pytest.mark.parametrize("change", [dict(seq=1), dict(seq=3), dict(seq=0),
                                    dict(first=40), dict(first=0), dict(hz=500),
                                    dict(unit="unknown"), dict(origin="live")])
def test_bad_transport(change):
    a, b, *_ = simulation(4)
    with pytest.raises(ValueError):
        list(checked([a, replace(b, **change)], "synthetic"))


def test_live_clock_and_channel_identity():
    a, b, *_ = simulation(4)
    a = replace(a, origin="live", device_ns=1000)
    b = replace(b, origin="live", device_ns=100001000)
    assert len(list(checked([a, b], "live"))) == 2
    for invalid in (replace(b, device_ns=10), replace(b, names=b.names[::-1])):
        with pytest.raises(ValueError):
            list(checked([a, invalid], "live"))
    with pytest.raises(ValueError):
        canonical([" Cz", "cz"])
