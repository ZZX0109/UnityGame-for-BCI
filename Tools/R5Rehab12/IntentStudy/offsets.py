"""Orthogonalize the two estimated rhythms against each other and a channel intercept."""

import argparse
import tempfile
from pathlib import Path

import experiment
import transfer

MODES = ("filtered", "tuned_bands", "joint_fit")
PAIRS = range(18000, 18128)
CONTROLS = range(19000, 19128)


def basis(n, bands):
    """Map a trailing window to complex sine/cosine coefficients on an arbitrary grid.
    The n/2 coefficient cancels the original feature extractor's 2/n convention.
    """
    import numpy as np

    phases = 2 * np.pi * np.outer(np.arange(n) / 250, bands)
    X = np.column_stack((np.cos(phases), np.sin(phases), np.ones(n)))
    if np.linalg.cond(X) > 10:
        raise ValueError("ill-conditioned rhythm estimate")
    inverse = np.linalg.pinv(X)
    return (inverse[:2] + 1j * inverse[2:4]).T * n / 2


class Adjusted(transfer.Transfer):
    def stream(self, mode):
        if mode != "joint_fit":
            return super().stream(mode)
        import estimator as e

        class Joint(e.Online):
            bases = None

            def vector(self, window):
                sensors = window[e.ELECTRODES]
                if self.bases is None:
                    freqs = transfer.estimate_bands(sensors[:3])
                    self.bases = {n: basis(n, freqs) for n in e.BASIS}
                return e.features(sensors[None], self.reference, self.bases)[0]

        return Joint(self.base, "filtered")


def job(task):
    from dataclasses import replace

    import numpy as np
    from cohorts import negative

    kind, seed = task
    if kind == "negative":
        trials = negative(seed)
    else:
        trials = list(zip(("grip", "idle"), transfer.variable(seed)))
        if kind == "dc":
            rng = np.random.default_rng([902, seed])
            bias = rng.uniform(-15.0, 15.0, 32)
            trials = [(k, replace(v, samples=v.samples + bias)) for k, v in trials]
    return experiment.decode_cases(kind, seed, trials, WEIGHTS, MODES)


def main():
    global WEIGHTS
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("repository", type=Path)
    ap.add_argument("output", type=Path)
    ap.add_argument("--workers", type=int, choices=(1, 2, 3), default=1)
    args = ap.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as d:
        work = Path(d)
        experiment.setup(args.repository, work)
        import estimator

        WEIGHTS = Adjusted(estimator.fit(), None)
        tasks = [(kind, seed) for kind in ("variable", "dc") for seed in PAIRS]
        tasks.extend(("negative", seed) for seed in CONTROLS)
        experiment.batches(tasks, work, args.workers, args.output / "offsets.csv", job)


if __name__ == "__main__":
    main()
