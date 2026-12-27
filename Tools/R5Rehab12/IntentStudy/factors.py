"""Factorial follow-up, same seed in all four signal conditions. No new training or tuning."""

import argparse
import tempfile
from pathlib import Path

import experiment
import transfer

CELLS = {
    "clean": (False, False),
    "interference": (False, True),
    "compressed": (True, False),
    "both": (True, True),
}
SEEDS = range(17000, 17256)


def job(task):
    from cohorts import nuisance, paired

    cell, identity = task
    compress, interfere = CELLS[cell]
    signals = paired(identity, shifted=True, drift_source=True)
    cases = [
        (k, nuisance(x, identity, compress=compress, interfere=interfere))
        for k, x in zip(("grip", "idle"), signals)
    ]
    return experiment.decode_cases(
        cell, identity, cases, WEIGHTS, ("filtered", "tuned_bands")
    )


def main():
    global WEIGHTS
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("repository", type=Path)
    ap.add_argument("output", type=Path)
    ap.add_argument("--workers", type=int, choices=(1, 2, 3), default=2)
    args = ap.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as d:
        work = Path(d)
        experiment.setup(args.repository, work)
        import estimator

        WEIGHTS = transfer.Transfer(estimator.fit(), None)
        tasks = [(cell, seed) for cell in CELLS for seed in SEEDS]
        experiment.batches(tasks, work, args.workers, args.output / "factors.csv", job)


if __name__ == "__main__":
    main()
