"""In-memory age boundaries for fragmented live packets. No I/O or device clock."""
import json
from unittest.mock import MagicMock

import numpy as np
import pytest

from . import protocol
from .clock_fixtures import limit_model
from .ofner_gdf import EEG, FS
from .sources import Block

BASE = 10**17
PERIOD = 1_000_000_000 // FS
BUDGET = 250_000_000


@pytest.fixture(scope="module")
def model():
    return limit_model(FS)


@pytest.fixture
def live(monkeypatch, model):
    transport = MagicMock()
    monkeypatch.setattr(protocol.socket, "socket", transport)
    now = BASE
    monkeypatch.setattr(protocol.time, "monotonic_ns", lambda: now)
    encode = protocol.encode

    def publish(rows, step, *, split=0, age=BUDGET, delay=0, shift=0, fault=None, show=False):
        # The last step starts in its own block, a previous block, or a
        # short partial block. Keep all earlier heartbeats on time.
        start = (step-1)*64
        stop = start+64
        # A negative split appends the partial step to the preceding block.
        cut = start+abs(split)
        ends = [*range(64, start, 64), cut, stop]
        if split > 0:
            ends.insert(-2, start)
        data = np.random.default_rng(1800).normal(size=(stop, len(EEG)))
        valid = np.ones(stop, bool)
        if fault == "flag":
            valid[-1] = False
        elif fault == "masked":
            data = np.ma.array(data, mask=False)
            data[-1, -1] = np.ma.masked
        elif fault == "nan":
            data[-1, 0] = np.nan

        def stream():
            nonlocal now
            first = 0
            for seq, end in enumerate(ends, 1):
                stamp = BASE+first*PERIOD+(shift if first == start else 0)
                now = BASE+start*PERIOD+age if end == stop else stamp+(end-first-1)*PERIOD
                yield Block("live", seq, first, FS, tuple(EEG), "uV",
                            data[first:end], valid[first:end], stamp)
                first = end
            if fault:
                raise AssertionError("read past the fault")

        def slow_encode(row):
            nonlocal now
            payload = encode(row)
            if row["seq"] == step:
                now += delay
            return payload

        monkeypatch.setattr(protocol, "encode", slow_encode)
        try:
            protocol.publish_live(stream(), model, "fixture", show_scope=show)
        finally:
            calls = transport.return_value.__enter__.return_value.sendto.call_args_list
            rows.extend(json.loads(c.args[0]) for c in calls)
    return publish


@pytest.mark.parametrize("step", [16, 17])
@pytest.mark.parametrize("split", [-31, 0, 1, 31, 63])
@pytest.mark.parametrize("show", [False, True])
@pytest.mark.parametrize("late", [False, True])
def test_check_oldest_new_sample_after_encoding(live, step, split, show, late):
    rows = []
    if late:
        with pytest.raises(ValueError, match="stale"):
            live(rows, step, split=split, delay=1, show=show)
        assert len(rows) == step
    else:
        live(rows, step, split=split, show=show)
        assert len(rows) == step+2
        assert rows[-1]["reason"] == "end"
        assert rows[step]["decision"] == (step == 16)
        assert ("power" in rows[step]) == show
    assert [r["tMs"] for r in rows[:step]] == [i*125 for i in range(step)]
    assert sum(r["decision"] for r in rows) == int(not late or step == 17)


@pytest.mark.parametrize("split", [-17, 1, 63])
def test_old_pending_sample_expired_when_fresh_fragment_arrives(live, split):
    rows = []
    with pytest.raises(ValueError, match="stale"):
        live(rows, 17, split=split, age=BUDGET+1)
    assert len(rows) == 17 and rows[-1]["decision"] and rows[-1]["tMs"] == 2000


@pytest.mark.parametrize("fault", ["flag", "masked", "nan"])
@pytest.mark.parametrize("split", [0, 1, 63])
@pytest.mark.parametrize("boundary", ["expired", "future", "first", "last", "pending"])
def test_transport_fault_precedes_loss_but_valid_stop_survives_delay(live, fault, split, boundary):
    rows = []
    # Age is relative to the first point of the step, not the final fragment.
    age = {"expired": BUDGET+split*PERIOD+1, "future": 63*PERIOD-1,
           "first": BUDGET+split*PERIOD, "last": 63*PERIOD, "pending": BUDGET+1}[boundary]
    if boundary in ("expired", "future") or (boundary == "pending" and not split):
        with pytest.raises(ValueError, match="future or stale"):
            live(rows, 18, split=split, age=age, fault=fault)
        assert len(rows) == 18
    else:
        live(rows, 18, split=split, age=age, delay=BUDGET, fault=fault)
        assert len(rows) == 19
        stop = rows[-1]
        assert (stop["command"], stop["reason"], stop["tMs"]) == ("STOP", "invalid_signal", 2250)
        assert not stop["decision"] and stop["prediction"] is stop["score"] is None
    assert rows[16]["decision"] and not rows[17]["decision"]
    for key in ("command", "prediction", "score", "reason"):
        assert rows[16][key] == rows[17][key]


@pytest.mark.parametrize("shift", [-1, 1])
def test_exact_first_timestamp_in_partial_step_survives_jitter(live, shift):
    rows = []
    if shift < 0:
        with pytest.raises(ValueError, match="stale"):
            live(rows, 16, split=7, shift=shift)
        assert len(rows) == 16
    else:
        live(rows, 16, split=7, shift=shift, delay=1)
        assert rows[16]["decision"] and rows[-1]["command"] == "STOP"


@pytest.mark.parametrize("step", [16, 17])
def test_backward_clock_during_encoding_rejects_estimate(live, step):
    rows = []
    with pytest.raises(ValueError, match="future or stale"):
        live(rows, step, split=7, age=180_000_000, delay=-1)
    assert len(rows) == step


def test_warmup_expires_before_first_write(monkeypatch, model):
    transport = MagicMock()
    monkeypatch.setattr(protocol.socket, "socket", transport)
    times = iter((BASE+63*PERIOD, BASE+BUDGET+1))
    monkeypatch.setattr(protocol.time, "monotonic_ns", lambda: next(times))
    block = Block("live", 1, 0, FS, tuple(EEG), "uV", np.zeros((64, len(EEG))), np.ones(64), BASE)
    with pytest.raises(ValueError, match="stale"):
        protocol.publish_live([block], model, "fixture")
    transport.return_value.__enter__.return_value.sendto.assert_not_called()
