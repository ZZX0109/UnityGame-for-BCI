"""Create an offline M12 paired replay. Reads only saved, synthetic trial logs."""

import argparse
import csv
import gzip
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent
DEFAULT = HERE.parents[2] / "Docs/R5Rehab12/IntentStudy/trials.csv.gz"
SEEDS = {"old": range(5000, 5048), "new": range(10000, 11024)}
MODELS = ("r4", "filtered")
TIMES = range(1000, 6201, 200)
WINDOW = (1300, 5800)
OUTCOMES = {"strict", "placed_wrong", "held_reject", "no_close", "miss", "unfinished"}


def read_row(row):
    """Verify R5.2 replay clocks and preserve logged actions, even for failed trials."""
    cmd = row["commands"]
    ref = row["reference"]
    if len(cmd) != len(TIMES) or set(cmd) - set("COR?") or len(ref) != len(cmd):
        raise ValueError("unexpected decision stream")
    # Old log snapshots retained cropped tail labels. The study excludes that tail.
    ref = "".join(c if t < WINDOW[1] else "-" for t, c in zip(TIMES, ref))
    expected = "".join(
        "-" if t >= WINDOW[1] else
        "C" if 1000 < t <= 3000 else
        "O" if 4000 < t <= 6000 else "R"
        for t in TIMES
    )
    if ref != expected:
        raise ValueError("unexpected fixed-timing reference")
    times = [int(s) for s in row["actions_ms"].split("|") if s]
    halt = int(row["halt_ms"]) if row["halt_ms"] else None
    n = int(row["decisions"])
    if not 1 <= n <= 26 or TIMES[n - 1] != (6000 if halt is None else halt):
        raise ValueError("inconsistent last processed decision")
    rejects = int(row["rejects"])
    if rejects != cmd[:n].count("?"):
        raise ValueError("reject count includes an unprocessed decision")
    if times != sorted(set(times)):
        raise ValueError("unordered actions")
    wrong = 0
    for k, t in enumerate(times):
        action = "CO"[k % 2]
        if t not in TIMES[:n] or not WINDOW[0] <= t < WINDOW[1] or cmd[TIMES.index(t)] != action:
            raise ValueError("action not backed by a processed command")
        wrong += ref[TIMES.index(t)] != action
    code = row["outcome"]
    placed = code in ("strict", "placed_wrong")
    strict = placed and len(times) == 2 and wrong == 0
    if (code not in OUTCOMES or int(row["wrong_actions"]) != wrong
            or placed != int(row["placed"]) or strict != int(row["strict"])
            or strict != (code == "strict") or placed != (halt is None)
            or (code == "held_reject" and cmd[n - 1] != "?")):
        raise ValueError("inconsistent outcome")
    return ref, {
        "cmd": cmd, "times": times, "halt": halt, "n": n,
        "rejects": rejects, "wrong": wrong, "code": code,
    }


def read_pairs(path):
    opener = gzip.open if path.suffix == ".gz" else open
    groups = {cohort: {} for cohort in SEEDS}
    with opener(path, "rt", encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            cohort, model = row["cohort"], row["model"]
            if (cohort not in groups or model not in MODELS
                    or row["arm"] != "fixed50" or row["kind"] != "grip"):
                continue
            seed, offset = int(row["seed"]), int(row["offset_mm"])
            try:
                ref, record = read_row(row)
                trial = groups[cohort].setdefault(seed, {"seed": seed, "mm": offset, "ref": ref})
                if model in trial or trial["mm"] != offset or trial["ref"] != ref:
                    raise ValueError("duplicate model or inconsistent pairing")
                trial[model] = record
            except ValueError as exc:
                raise ValueError(f"{cohort}/{seed}/{model}: {exc}") from exc
    for cohort, seeds in SEEDS.items():
        trials = groups[cohort]
        if trials.keys() != set(seeds) or any(not all(m in t for m in MODELS) for t in trials.values()):
            raise ValueError(f"{cohort}: expected {len(seeds)} complete pairs")
        groups[cohort] = [trials[s] for s in seeds]
    return {"times": list(TIMES), "groups": groups}


def build(source, output):
    data = read_pairs(source)
    template = (HERE / "view.html").read_text(encoding="utf-8")
    payload = json.dumps(data, separators=(",", ":")).replace("<", r"\u003c")
    if template.count("__TRIALS__") != 1:
        raise ValueError("missing template slot")
    output.write_text(template.replace("__TRIALS__", payload), encoding="utf-8")
    for name, rows in data["groups"].items():
        for m in MODELS:
            strict = sum(r[m]["code"] == "strict" for r in rows)
            placed = strict + sum(r[m]["code"] == "placed_wrong" for r in rows)
            print(f"{name} {m} n={len(rows)} placed={placed} strict={strict}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, default=DEFAULT)
    parser.add_argument("--output", type=Path, default=Path("R5.2-Compare.html"))
    args = parser.parse_args()
    build(args.input, args.output)
