"""Replay every PadStudy first attempt without regrasping. Attach release diagnostics."""

import csv
from pathlib import Path

import pybullet as p

from scene import trial

ARCHIVE = Path(__file__).resolve().parents[3] / "Docs/R5Rehab12/PadStudy/trials.csv"


def replay(folder):
    folder.mkdir(parents=True, exist_ok=True)
    with ARCHIVE.open() as old, (folder / "archive.csv").open("w", newline="") as new:
        writer = None
        count = 0
        for prior in csv.DictReader(old):
            row = trial(int(prior["seed"]), prior["mode"], prior["condition"])
            # Older records lack motion diagnostics. Preserve a compact replay table.
            columns = list(row)[: list(row).index("displacement_mm") + 1]
            row = {key: row[key] for key in columns}
            for key, expected in prior.items():
                if key not in ("retry", "retry_blocked_by") and str(row[key]) != expected:
                    raise RuntimeError((row, key, expected))
            if writer is None:
                writer = csv.DictWriter(new, list(row), lineterminator="\n")
                writer.writeheader()
            writer.writerow(row)
            count += 1
            if count % 240 == 0:
                print("Verified", count, flush=True)
    if count != 1920:
        raise RuntimeError(count)


if __name__ == "__main__":
    import sys

    p.connect(p.DIRECT)
    try:
        replay(Path(sys.argv[1]))
    finally:
        p.disconnect()
