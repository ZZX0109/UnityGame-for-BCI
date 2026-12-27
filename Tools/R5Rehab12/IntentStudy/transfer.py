"""Secondary experiment with two fresh cohorts and a separate random-phase simulator."""

import argparse
import tempfile
from pathlib import Path

import experiment

METHODS = ("r4", "refit", "spatial", "linear_filter", "filtered", "tuned_bands")
BRIDGE = range(15000, 15256)
VARIABLE = range(16000, 16256)


def variable(seed):
    """An out-of-generator control, not a human EEG model. No use of R4.synthesize.
    Independent rhythm frequencies, random phase and smooth changes of amplitude.
    """
    import numpy as np
    from cohorts import NAMES, Trial
    from scipy.signal import lfilter

    rng = np.random.default_rng([352, seed])
    time = np.arange(1550) / 250
    dims = (len(time), len(NAMES))
    mu, beta = rng.uniform(9, 11), rng.uniform(18, 22)
    strength = rng.uniform(0.78, 1.22)
    scalp = rng.uniform(0.01, 0.07, len(NAMES))
    for name, weight in zip(
        ("C3", "FC1", "CP1", "Cz", "FC5", "CP5"), (1, 0.7, 0.7, 0.45, 0.26, 0.26)
    ):
        scalp[NAMES.index(name)] = rng.uniform(0.9, 1.1) * weight
    gain = np.exp(rng.normal(0, 0.16, len(NAMES)))
    rho = rng.uniform(0.72, 0.97)
    noise = lfilter(
        [rng.uniform(2.2, 5.4) * np.sqrt(1 - rho**2)],
        [1.0, -rho],
        rng.normal(size=dims),
        axis=0,
    )
    line = 2 * np.pi * rng.choice([50, 60]) * time[:, None]
    noise += 1.2 * np.sin(line + rng.uniform(0, 2 * np.pi, len(NAMES)))

    def wave(f):
        return np.sin(2 * np.pi * f * time + rng.uniform(0, 2 * np.pi))

    noise += wave(10.5)[:, None] * rng.normal(0, 0.55, len(NAMES))
    noise[:, NAMES.index("C4")] += 4.0 * wave(11.0)
    noise[:, NAMES.index("Oz")] += 6.0 * wave(10.5)
    background = 9 * wave(mu)
    fast = 4.5 * wave(beta)
    low = wave(rng.uniform(0.6, 1.0))

    # Finite, one-sided ramps. The matched idle sibling has exactly the same noise.
    def envelope(start, end):
        on = ((time >= start) & (time < end)).astype(float)
        return np.convolve(on, np.ones(30) / 30, "full")[: len(time)]

    cl, op = envelope(1, 3), envelope(4, 6)

    def simulate(close, opened, active):
        source = background * (1 - strength * (0.70 * close + 0.58 * opened))
        source += fast * (1 - strength * (0.38 * close + 0.48 * opened))
        source += low * (-4 * close + 2.5 * opened) * strength
        data = (noise + source[:, None] * scalp) * gain
        return Trial(
            data,
            np.ones(1550, bool),
            (1000, 3000) if active else (0, 0),
            (4000, 6000) if active else (0, 0),
        )

    grip, idle = simulate(cl, op, True), simulate(0.0, 0.0, False)
    np.testing.assert_array_equal(grip.samples[:250], idle.samples[:250])
    return grip, idle


def refit():
    """Same 19,968 training windows and supervision as the new models. Original 9 features."""
    import estimator as e
    import numpy as np

    x, y = [], []
    for seed in e.TRAIN:
        samples, _, events = e.signals.stream(seed)
        for i in range(0, len(samples) - 249, 50):
            x.append(e.decoder.sim_features(samples[i : i + 250].T))
            y.append(e.signals.target_at(events, 800 + 4 * i))
    if len(x) != 19968:
        raise ValueError("incomplete matched training data")
    return e.decoder.Model("sim32", e.decoder.classifier(np.stack(x), np.array(y)))


def estimate_bands(sensors):
    """Pick once from the first fully observed second. No frequency or phase metadata."""
    import numpy as np

    means = sensors.mean(axis=1, keepdims=True)

    def peak(start, end):
        grid = np.arange(start, end + 0.05, 0.1)
        signal = (sensors - means) @ np.exp(
            2j * np.pi * np.outer(np.arange(250) / 250, grid)
        )
        return grid[np.argmax(np.mean(np.abs(signal), axis=0))]

    return peak(8.8, 11.2), peak(17.8, 22.2)


class Transfer:
    def __init__(self, base, retrained):
        self.base = base
        self.retrained = retrained

    def stream(self, mode):
        import estimator as e
        import numpy as np

        if mode == "refit":
            return self.retrained
        if mode != "tuned_bands":
            return self.base.stream(mode)

        class Adaptive(e.Online):
            bands = None

            def vector(self, window):
                sensors = window[e.ELECTRODES]
                if self.bands is None:
                    self.bands = estimate_bands(sensors[:3])
                    self.bases = {
                        n: np.exp(2j * np.pi * np.outer(np.arange(n) / 250, self.bands))
                        for n in e.BASIS
                    }
                return e.features(sensors[None], self.reference, self.bases)[0]

        return Adaptive(self.base, "filtered")


def job(identity):
    from cohorts import paired

    family = "bridge" if identity in BRIDGE else "variable"
    signals = paired(identity) if family == "bridge" else variable(identity)
    return experiment.decode_cases(
        family, identity, zip(("grip", "idle"), signals), WEIGHTS, METHODS
    )


def main():
    global WEIGHTS
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("repository", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--workers", type=int, choices=(1, 2, 3), default=2)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as d:
        work = Path(d)
        experiment.setup(args.repository, work)
        import estimator

        WEIGHTS = Transfer(estimator.fit(), refit())
        experiment.batches(
            [*BRIDGE, *VARIABLE], work, args.workers, args.output / "transfer.csv", job
        )


if __name__ == "__main__":
    main()
