"""Signal fixtures only. Never use these tests to report participant performance."""
from dataclasses import replace

import numpy as np
import pytest

from .decoder import fit_ofner, Model, train_sim, TRAIN
from .ofner_gdf import EEG, FS, cut_run
from .protocol import decode, external
from .sources import arrays, simulation


@pytest.fixture(scope="module")
def blocks():
    return list(simulation(8))


@pytest.fixture(scope="module")
def sim():
    return train_sim()


def test_causal_and_chunk_invariant(blocks, sim):
    data = np.concatenate([b.data for b in blocks])

    def run(size):
        raw = arrays(data, np.ones(len(data)), 250, blocks[0].names, "synthetic", size=size)
        return list(decode(raw, "synthetic", sim, session="test", show_scope=True))

    a = run(7)
    assert a == run(111)
    data[1000:] *= 10
    assert a[:41] == run(111)[:41]
    assert a[10]["decision"] and a[10]["tMs"] == 1000 and len(a[10]["power"]) == 40
    assert all("target" not in p and "actual" not in p for p in a)
    assert a[0]["command"] == "REST" and a[-1]["command"] == "STOP"


def test_invalid_domain(blocks, sim):
    with pytest.raises(ValueError):
        next(decode(blocks, "synthetic", Model("M1", None)))
    for change in (dict(names=blocks[0].names[::-1]), dict(hz=512), dict(origin="recorded")):
        with pytest.raises(ValueError):
            sim.check(replace(blocks[0], **change))


@pytest.mark.parametrize("fault", ["drop", "flat", "nan"])
def test_loss(sim, blocks, fault):
    bad = replace(blocks[0], data=blocks[0].data.copy(), valid=blocks[0].valid.copy())
    if fault == "drop":
        bad.valid[0] = False
    elif fault == "flat":
        bad.data[:, 3] = 0
    else:
        bad.data[0, 0] = np.nan
    last = list(decode([replace(bad, first=b.first, seq=b.seq) for b in blocks],
                       "synthetic", sim))[-1]
    assert last["command"] == "STOP" and last["quality"] == "lost"


@pytest.mark.parametrize("method", ["M1", "tangent"])
def test_real_classifiers_on_random_fixture(method):
    rng = np.random.default_rng(88)
    events = [(0, 1540), (3*FS, 1541), (6*FS, 1542)]
    records = {i: cut_run(rng.normal(size=(61, 9*FS)), events, i, {}) for i in TRAIN}
    model = fit_ofner(records, method)
    raw = rng.normal(size=(9*FS, 61))
    batch = cut_run(raw.T.copy(), events, 9, {})
    rows = list(decode(arrays(raw, np.ones(len(raw)), FS, EEG, "recorded", unit="V", size=73),
                       "recorded", model))
    assert rows[16]["tMs"] == 2000 and rows[16]["decision"]
    for i, x in enumerate(batch.windows):
        label, score = model.predict(x)
        p = rows[20 + 24*i]
        assert p["prediction"] == label and p["score"] == pytest.approx(score, abs=1e-7)
        assert p["command"] == (label if score >= .6 else "REJECT")
        assert "c3" not in p
    raw[2*FS:] *= 100
    r = list(decode(arrays(raw, np.ones(len(raw)), FS, EEG, "recorded", unit="V"), "recorded", model))
    assert r[16]["score"] == rows[16]["score"]


def test_external(blocks, sim):
    rows = [dict(p, origin="external", model="test") for p in decode(blocks, "synthetic", sim)]
    assert list(external(rows)) == rows
    for k, v in [("seq", 1), ("side", "left"), ("target", "OPEN"), ("command", "HOLD"),
                 ("session", "old"), ("score", -1), ("tMs", 9999)]:
        with pytest.raises(ValueError):
            list(external(rows[:2]+[dict(rows[2], **{k: v})]+rows[3:]))


def test_live_rejects_stale_acquisition_before_send(monkeypatch):
    from . import protocol
    b = next(arrays(np.zeros((64, 61)), np.ones(64), FS, EEG, "live"))
    monkeypatch.setattr(protocol.time, "monotonic_ns", lambda: 1_000_000_000)
    for stamp in (0, 900_000_000):
        with pytest.raises(ValueError, match="future or stale"):
            protocol.publish_live([replace(b, device_ns=stamp)], Model("M1", None), "fixture")


def test_units_and_dropout_clock(blocks, sim):
    a, b = blocks[:2]
    valid = b.valid.copy()
    valid[9] = False
    output = list(decode([a, replace(b, valid=valid)], "synthetic", sim))
    assert output[-1]["tMs"] == 140 and output[-1]["command"] == "STOP"
    raw = next(arrays(np.zeros((64, 61)), np.ones(64), FS, EEG, "recorded", unit="GDF:0"))
    native = Model("tangent", None, native="GDF:0")
    native.check(raw)
    for unit in ("GDF:512", "uV"):
        with pytest.raises(ValueError):
            native.check(replace(raw, unit=unit))
