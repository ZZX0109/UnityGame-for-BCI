"""Use the unmodified R5 physics and controller. The evaluator alone reads mass."""

import sys
import csv
import collections
from pathlib import Path
from trial import ROOT, dump, revision

sys.path.insert(0, str(ROOT / "Tools/R5Rehab12/PadControl"))
from experiment import run_one, p


def summarize(rows):
    cells = collections.defaultdict(lambda: [0, 0])
    failures = []
    for r in rows:
        mass = float(r["mass_g"])
        band = "light" if mass < 100 else "medium" if mass < 200 else "heavy"
        cell = cells["/".join((band, r["mode"], r["arm"], r["condition"]))]
        cell[0] += int(r["accepted"])
        cell[1] += 1
        if mass >= 200 and not int(r["accepted"]) and r["condition"] == "slick":
            failures.append([r[k] for k in ("seed", "mode", "arm", "outcome", "stop")])
    return dict(n=len(rows), accepted_total=cells, slickHeavy=failures)


def study(folder):
    folder = Path(folder)
    folder.mkdir(parents=True, exist_ok=True)
    with (ROOT / "Docs/R5Rehab12/PadControl/trials.csv").open() as f:
        old = list(csv.DictReader(f))
    if len(old) != 7296:
        raise ValueError("R5 mismatch")
    dump(folder / "archive.json", summarize(old))
    p.connect(p.DIRECT)
    try:
        for part, seeds in [
            ("dev", range(61000, 61020)),
            ("test", range(62000, 62100)),
        ]:
            rows = []
            for seed in seeds:
                for mode in ["pinch", "tripod", "wrap"]:
                    for condition in ["reduced", "slick"]:
                        for arm in ["original", "adaptive"]:
                            rows.append(run_one(part, seed, mode, condition, arm))
                if len(rows) % 120 == 0:
                    dump(
                        folder / (part + ".json"),
                        dict(sha=revision(), **summarize(rows)),
                    )
                    with (folder / (part + ".csv")).open("w") as f:
                        w = csv.DictWriter(
                            f, fieldnames=rows[0].keys(), lineterminator="\n"
                        )
                        w.writeheader()
                        w.writerows(rows)
                    print(part, len(rows), flush=True)
    finally:
        p.disconnect()


if __name__ == "__main__":
    study(sys.argv[1])
