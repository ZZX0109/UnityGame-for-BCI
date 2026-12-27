"""Waveforms first. Reference annotations stay outside the estimator and task runner."""

from dataclasses import dataclass

import numpy as np
from r4 import synthetic
from scipy.signal import lfilter

HZ = 250
NAMES = synthetic.CHANNELS_32
TRAIN = tuple(range(6000, 6128))
TUNE = tuple(range(7000, 7128))
OLD = tuple(range(5000, 5048))
FRESH = tuple(range(10000, 11024))
SHIFT = tuple(range(12000, 12256))
CONTROL = tuple(range(13000, 13256))


@dataclass(frozen=True)
class Trial:
    samples: np.ndarray
    valid: np.ndarray
    close: tuple
    opened: tuple

    def truth(self, ms):
        if self.close[0] < ms <= self.close[1]:
            return "CLOSE"
        if self.opened[0] < ms <= self.opened[1]:
            return "OPEN"
        return "REST"


def paired(identity, shifted=False, *, drift_source=False):
    """Reproduce IntentLab's old crop and matched idle control, with independent new seeds.
    In the stress arm, alter durations and crop position without cutting or joining events.
    """
    if shifted:
        rng = np.random.default_rng([526, identity])
        rest = rng.integers(11, 15) / 10
        act = rng.integers(14, 20) / 10
        lead = rng.integers(10, round(rest * 10) + 1) / 10
    else:
        rest, act, lead = 1.0, 2.0, 1.0
    start = round((2 * rest + act - lead) * HZ)
    # 1525 samples at speed 1.02 require source indices through ceil(1524*1.02).
    stop = start + (1556 if drift_source else 1550)
    rng = np.random.default_rng([422, identity])
    gain = np.exp(rng.normal(0, 0.16, len(NAMES)))
    rho = rng.uniform(0.72, 0.97)
    amplitude = rng.uniform(1, 5)
    line = int(rng.choice([50, 60]))
    noise = np.random.default_rng([155, identity]).normal(size=(12 * HZ, len(NAMES)))
    colored = lfilter([amplitude * np.sqrt(1 - rho * rho)], [1.0, -rho], noise, axis=0)

    def generate(rest_s):
        x, ok, events, _ = synthetic.synthesize(
            12, HZ, identity, 2.0, line, 10.0, 0.0, rest_s, act
        )
        times = [
            (
                e.state,
                round(e.onset_s * 1000) - start * 4,
                round((e.onset_s + e.duration_s) * 1000) - start * 4,
            )
            for e in events
            if e.state != "REST" and e.onset_s * HZ >= start and e.onset_s * HZ < stop
        ]

        def interval(name):
            return next(((a, b) for cmd, a, b in times if cmd == name), (0, 0))

        return Trial(
            (x * gain + colored)[start:stop],
            ok[start:stop],
            interval("CLOSE"),
            interval("OPEN"),
        )

    grip = generate(rest)
    idle = generate(10.0)
    assert not idle.close[1] and not idle.opened[1]
    assert np.array_equal(grip.samples[:HZ], idle.samples[:HZ])
    return grip, idle


def negative(identity):
    """Counterexamples with no valid grasp-release pair. Same montage, independent noise."""
    rng = np.random.default_rng([1252, identity])
    gain = np.exp(rng.normal(0, 0.16, len(NAMES)))
    rho = rng.uniform(0.72, 0.97)
    amplitude = rng.uniform(1, 5)
    line = int(rng.choice([50, 60]))
    noise = np.random.default_rng([553, identity]).normal(size=(14 * HZ, len(NAMES)))
    colored = lfilter([amplitude * np.sqrt(1 - rho * rho)], [1.0, -rho], noise, axis=0)
    for kind, duration, start in [
        ("open_only", 5.5, 0),
        ("close_only", 5.5, 1625),
        ("reversed", 2.0, 0),
    ]:
        x, ok, events, _ = synthetic.synthesize(
            14, HZ, identity, 2.0, line, 10.0, 0.0, 1.0, duration
        )
        snippet = (x * gain + colored)[start : start + 1550]
        assert len(snippet) == 1550

        def interval(cmd, events=events, start=start):
            for e in events:
                begin = round(e.onset_s * HZ) - start
                if e.state == cmd and 0 <= begin < 1550:
                    return (begin * 4, begin * 4 + round(e.duration_s * 1000))
            return (0, 0)

        yield (
            kind,
            Trial(
                snippet, ok[start : start + 1550], interval("CLOSE"), interval("OPEN")
            ),
        )


def nuisance(trial, identity, *, compress=True, interfere=True):
    """Smooth 2% rhythm drift via time compression. Advanced labels used only in scoring."""
    # Use the 6.224 s source prefix for a 6.1 s input followed by its protocol end.
    xp = np.arange(len(trial.samples))
    speed = 1.02 if compress else 1.0
    grid = np.arange(1525) * speed
    if grid[-1] > xp[-1]:
        raise ValueError("insufficient samples for drift, extrapolation forbidden")
    signal = np.stack(
        [np.interp(grid, xp, channel) for channel in trial.samples.T], axis=1
    )
    rng = np.random.default_rng([5262, identity])
    # Extra band-limited interference common to both task and idle controls.
    t = np.arange(len(grid)) / HZ
    noise = np.sin(2 * np.pi * rng.uniform(8, 12) * t + rng.uniform(0, 2 * np.pi))
    if interfere:
        signal = signal + noise[:, None] * rng.normal(0, 1.25, len(NAMES))

    def rescale(bounds):
        return tuple(4 * int(np.ceil(b / 4 / speed)) for b in bounds)

    valid = (
        trial.valid[np.floor(grid).astype(int)] & trial.valid[np.ceil(grid).astype(int)]
    )
    return Trial(signal, valid, rescale(trial.close), rescale(trial.opened))
