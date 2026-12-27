"""Multiple decoder steps from one in-memory 512 Hz transport fragment."""
import json
from types import SimpleNamespace
from unittest.mock import MagicMock

import numpy as np
import pytest

from . import protocol
from .clock_fixtures import limit_model
from .ofner_gdf import EEG, FS
from .sources import Block

NS = 1_000_000_000
BASE = 10**17
PERIOD = NS // FS
START = 15*64
FIRST = BASE + START*PERIOD
LIMIT = 250_000_000


@pytest.fixture(scope="module")
def model():
    return limit_model(FS)


@pytest.fixture
def publish(monkeypatch, model):
    transport = MagicMock()
    monkeypatch.setattr(protocol, "socket", SimpleNamespace(socket=transport, AF_INET=2, SOCK_DGRAM=2))
    now = BASE
    utc = BASE
    monkeypatch.setattr(protocol, "time", SimpleNamespace(monotonic_ns=lambda: now, time_ns=lambda: utc))
    encode = protocol.encode

    def run(rows, *, partial=0, first_age=LIMIT, second_age=LIMIT, utc_delta=0,
            separate=False, invalid=False, show=False, following=None):
        data = np.random.default_rng(1838).normal(size=(START+128, len(EEG)))
        valid = np.ones(len(data), bool)
        valid[-1] = not invalid

        def fragments():
            nonlocal now, utc
            first = 0
            ends = list(range(64, START+1, 64))
            if partial:
                ends.append(START+partial)
            if separate:
                ends.append(START+64)
            ends.append(len(data))
            for seq, end in enumerate(ends, 1):
                now = BASE + (end-1)*PERIOD
                if end == len(data) and separate:
                    now = FIRST+first_age-1  # The new arrival precedes the last write.
                if end != len(data) or not separate:
                    utc = now
                yield Block("live", seq, first, FS, tuple(EEG), "uV",
                            data[first:end], valid[first:end], BASE+first*PERIOD)
                first = end
            if invalid:
                raise AssertionError("consumed input after STOP")
            if following:
                if first_age>LIMIT or second_age>LIMIT:
                    raise AssertionError("read ahead after an expired write")
                # Every variant has a bad first sample. Transport and
                # validity metadata must pass before that flag has meaning.
                stamp = BASE+first*PERIOD
                flags = np.array([0, 2 if following=="mask" else 1])
                if following=="clock":
                    stamp -= PERIOD
                if following=="stale":
                    now = stamp+LIMIT+1
                yield Block("live", seq+1, first, FS, tuple(EEG), "uV", data[:2], flags, stamp)
                raise AssertionError("read beyond final fault")

        def timed_encode(row):
            nonlocal now, utc
            if row["seq"] == 16:
                now = FIRST+first_age
                utc += utc_delta
            elif row["seq"] == 17:
                now = FIRST+64*PERIOD+second_age
            return encode(row)

        monkeypatch.setattr(protocol, "encode", timed_encode)
        try:
            protocol.publish_live(fragments(), model, "burst", show_scope=show)
        finally:
            writes = transport.return_value.__enter__.return_value.sendto.call_args_list
            rows.extend(json.loads(call.args[0]) for call in writes)
            assert [r["seq"] for r in rows] == list(range(len(rows)))
            assert [r["tMs"] for r in rows[:18]] == [125*i for i in range(min(18,len(rows)))]
    return run


@pytest.mark.parametrize("partial", [0, 1, 31, 63])
@pytest.mark.parametrize("show", [True, False])
@pytest.mark.parametrize("late", [None, 16, 17])
def test_each_step_has_its_own_age_budget(publish, partial, show, late):
    rows = []
    if late:
        with pytest.raises(ValueError, match="stale"):
            publish(rows, partial=partial, show=show, first_age=LIMIT+(late==16),
                    second_age=LIMIT+(late==17))
        assert len(rows)==late and all(r["command"]!="STOP" for r in rows)
    else:
        publish(rows, partial=partial, show=show)
        assert len(rows)==19 and rows[-1]["reason"]=="end"
        assert rows[16]["decision"] and not rows[17]["decision"]
        for key in ("command","prediction","reason","score","sentMs"):
            assert rows[16][key]==rows[17][key]
        assert ("power" in rows[17])==show


@pytest.mark.parametrize("partial", [0, 1, 31, 63])
@pytest.mark.parametrize("fault", ["backward_write","backward_arrival","backward_utc"])
def test_clock_cannot_regress_between_writes(publish, partial, fault):
    rows = []
    changes = {"backward_write":dict(second_age=LIMIT-64*PERIOD-1),
               "backward_arrival":dict(separate=True),
               "backward_utc":dict(utc_delta=-1_000_000)}
    with pytest.raises(ValueError, match="clock"):
        publish(rows, partial=partial, **changes[fault])
    assert len(rows)==17 and rows[-1]["decision"]


@pytest.mark.parametrize("partial", [0, 1, 31, 63])
@pytest.mark.parametrize("show", [True, False])
def test_terminal_second_step_preempts_heartbeat_even_if_encoding_is_slow(publish, partial, show):
    rows = []
    publish(rows, partial=partial, invalid=True, show=show, second_age=2*LIMIT)
    assert len(rows)==18 and rows[16]["decision"]
    stop = rows[17]
    assert (stop["command"],stop["reason"],stop["quality"])==("STOP","invalid_signal","lost")
    assert not stop["decision"] and stop["score"] is stop["prediction"] is None


@pytest.mark.parametrize("partial", [0, 1, 31, 63])
@pytest.mark.parametrize("late", [16, 17, None])
@pytest.mark.parametrize("following", ["mask", "clock", "stale", "loss"])
def test_expired_write_precedes_later_fragment_faults(publish, partial, late, following):
    rows = []
    if late or following!="loss":
        error = "stale" if late else {"mask":"invalid stream", "clock":"acquisition clock",
                                      "stale":"stale"}[following]
        with pytest.raises(ValueError, match=error):
            publish(rows, partial=partial, following=following, first_age=LIMIT+(late==16),
                    second_age=LIMIT+(late==17))
        assert len(rows)==(late or 18)
        assert all(r["command"]!="STOP" for r in rows)
    else:
        publish(rows, partial=partial, following=following)
        assert len(rows)==19
        stop = rows[-1]
        assert (stop["command"],stop["reason"],stop["tMs"])==("STOP","invalid_signal",2127)
    assert sum(r["decision"] for r in rows)==int(late!=16)
