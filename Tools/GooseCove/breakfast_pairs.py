"""Export matched synthetic practice inputs. No assistance, score or simulated result is generated.

Feed one sample at a time to B without lookahead. Push xyzMm is the side contact point,
other xyzMm values are bottom anchors in the table frame. Compare A's returned simulation
files shaped as {mode, inputSha256, trajectory: [{sourceSeq, xyzMm}, ...]} in mm.
"""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path


MODES = ("none", "fixed", "on-demand")
FLAGS = ("tracked", "supported", "contact", "open", "braced")


def inputs(rows):
    """Whitelist device facts. A repeated callback with identical facts adds no time step."""
    samples = []
    repeats = 0
    for row in rows:
        key = (int(row["epoch"]), row["layout"], int(row["seed"]), int(row["hand"]))
        if (row["input"] != "Synthetic" or key[1] not in ("Clear", "Side", "Blocked")
                or key[2] <= 0 or key[3] not in (0, 1)):
            raise ValueError("Expected a synthetic fixed-layout source")
        if not samples:
            initial = key
            start = int(row["source_ms"])
        if (key != initial or row["motion"] not in ("Open", "Push", "Begin", "Move", "Release", "Rest", "Cancel")
                or any(row[k] not in ("True", "False") for k in FLAGS)):
            raise ValueError("Mixed runs or invalid device facts")
        sample = dict(sourceSeq=int(row["seq"]), ms=int(row["source_ms"]) - start,
                      receivedMs=int(row["received_ms"]) - start, motion=row["motion"],
                      objectId=int(row["item_id"]), xyzMm=[int(row[k]) for k in ("x_mm", "y_mm", "z_mm")],
                      **{k: row[k] == "True" for k in FLAGS})
        if samples and sample == samples[-1]:
            repeats += 1
            continue
        if (sample["sourceSeq"] != len(samples) + 1 or sample["receivedMs"] < sample["ms"]
                or samples and (sample["ms"] <= samples[-1]["ms"]
                                or sample["receivedMs"] < samples[-1]["receivedMs"])):
            raise ValueError("Missing, conflicting or reversed input")
        samples.append(sample)
    if not samples:
        raise ValueError("Empty input")
    data = dict(version="breakfast/1", source="Synthetic", purpose="Practice", layout=initial[1],
                seed=initial[2], hand=initial[3], samples=samples)
    encoded = json.dumps(data, sort_keys=True, separators=(",", ":")).encode()
    return dict(inputSha256=hashlib.sha256(encoded).hexdigest(), **data), repeats


def export(data, folder):
    folder.mkdir(parents=True, exist_ok=True)
    paths = [folder / (mode + ".json") for mode in MODES]
    if any(path.exists() for path in paths):
        raise FileExistsError("Use a new output directory")
    for mode, path in zip(MODES, paths):
        with path.open("x", encoding="utf-8", newline="\n") as stream:
            json.dump(dict(mode=mode, **data), stream, indent=2)
            stream.write("\n")


def compare(data, left, right):
    """Reject missing observations, even after a divergence. Never interpolate."""
    if left["mode"] == right["mode"]:
        raise ValueError("Choose two different policies")
    samples = data["samples"]
    for run in (left, right):
        if run["mode"] not in MODES or run["inputSha256"] != data["inputSha256"]:
            raise ValueError("Unmatched policy or source")
        if len(run["trajectory"]) != len(samples):
            raise ValueError("Incomplete or extended trajectory")
        for s, point in zip(samples, run["trajectory"]):
            xyz = point["xyzMm"]
            if (type(point["sourceSeq"]) is not int or point["sourceSeq"] != s["sourceSeq"]
                    or not isinstance(xyz, list) or len(xyz) != 3
                    or any(type(x) not in (int, float) or not math.isfinite(x) for x in xyz)):
                raise ValueError("Invalid observation or sample order")
    for s, a, b in zip(samples, left["trajectory"], right["trajectory"]):
        if a["xyzMm"] != b["xyzMm"]:
            return dict(sourceSeq=s["sourceSeq"], ms=s["ms"], leftMm=a["xyzMm"], rightMm=b["xyzMm"])
    return None


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path)
    options = parser.add_mutually_exclusive_group(required=True)
    options.add_argument("--out", type=Path)
    options.add_argument("--compare", type=Path, nargs=2)
    args = parser.parse_args()
    with args.csv.open(encoding="utf-8-sig", newline="") as source:
        data, repeats = inputs(csv.DictReader(source))
    summary = dict(inputSha256=data["inputSha256"], frames=len(data["samples"]), repeatedCallbacks=repeats)
    if args.out:
        export(data, args.out)
        summary.update(inputsOnly=MODES)
    else:
        a, b = [json.loads(p.read_text(encoding="utf-8-sig")) for p in args.compare]
        summary.update(left=a["mode"], right=b["mode"], firstDivergence=compare(data, a, b))
    print(json.dumps(summary))
