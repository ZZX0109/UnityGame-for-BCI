"""Check the dedicated EX02 pinch and hand cycles after pad_contact.py and contacts.py."""
import argparse
import csv
import itertools
import math
from collections import Counter
from pathlib import Path


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as source:
        yield from csv.DictReader(source)


def write(path, columns, rows):
    with path.open("x", encoding="utf-8-sig", newline="") as fp:
        writer = csv.writer(fp)
        writer.writerow(columns.split(","))
        writer.writerows(rows)


def verify(root):
    units = list(read(root / "skin-units.csv"))
    require(len(units) == 90 and all(0 <= float(x["trueErrorMm"]) < .01 for x in units), "skin units")
    print("Skin reference maximum error (mm)", max(float(x["trueErrorMm"]) for x in units))
    logs = list(read(root / "contact-samples.csv"))
    require(len(logs) == 4824 and not any(x["fault"] for x in logs), "invalid kinematics")
    faces = list(read(root / "skin-gaps.csv"))
    wires = list(read(root / "wire-gaps.csv"))
    require(len(faces) == 9648 and len(wires) == 1512, "contact sample count")
    summary = []
    for side, size, pose in itertools.product("LR", "SML", "6789"):
        key = side + size + "-" + pose
        samples = [x for x in logs if x["side"] + x["size"] + "-" + x["pose"] == key]
        require([int(x["frame"]) for x in samples] == list(range(201)), key + " time")
        changes = []
        for n in range(3):
            path = [float(x["wire" + str(n)]) for x in samples]
            require(all(math.isfinite(t) and t > 0 for t in path) and path[0] == path[-1], key + " cable return")
            changes.extend(abs(a-b) for a, b in zip(path, path[1:]))
        dist = []
        for area in ("finger", "distal"):
            patch = [x for x in faces if x["case"] == key and x["region"] == area]
            require([int(x["frame"]) for x in patch] == list(range(201)), key + " " + area)
            require(all(int(x["intersection"]) == 0 and float(x["gapMm"]) > 0 for x in patch), key + " crossing")
            dist.append(min(float(x["gapMm"]) for x in patch))
        # This is a visual near-contact target, not physical contact or a scoring tolerance.
        require(dist[1] <= .2, key + " visual gap")
        lanes = [x for x in wires if x["case"] == key]
        require(len(lanes) == 63 and all(int(x["overlapSamples"]) == 0 for x in lanes), key + " wire overlap")
        summary.append([side,size,pose,len(samples),*dist,min(float(x["minCapsuleGapMm"]) for x in lanes),
                        max(changes),max(float(x["stroke4mm"]) for x in samples)])
    poses = list(read(root / "poses.csv"))
    require(len(poses) == 78 and all(x["count"] == "101" and x["failedFrames"] == "0" for x in poses), "six fits")
    pairs = {}
    for folder, count in ((root,162), (root / "Pinch",552)):
        seen = {x["pose"] for x in read(folder / "distances.csv")}
        require(len(seen) == count, "mesh sample count")
        hits = Counter()
        for x in read(folder / "hits.csv"):
            require(x["pose"] in seen, "mismatched pose")
            require(not (x["a"].startswith("H39_") and x["b"].startswith("H39_")),
                    f"source CAD clash {x['pose']} {x['a']} {x['b']}")
            lanes = {"H39_34": 0, "H39_36": 1, "H39_38": 2}
            def lane(name):
                return int(name[5]) if name.startswith("Cable") else lanes.get(name)
            a, b = lane(x["a"]), lane(x["b"])
            require(a is None or b is None or a == b,
                    f"crossed lane {x['pose']} {x['a']} {x['b']}")
            k = x["kind"]
            hits[k] += 1
            pair = k, x["a"], x["b"]
            row = pairs.setdefault(pair, [0, -1, ""])
            row[0] += 1
            n = int(x["trianglePairsCapped1024"])
            if n > row[1]:
                row[1:] = [n, ("sweep/" if count == 162 else "pinch/") + x["pose"]]
        print(count, "snapshots", dict(hits))
        require(not (set(hits) - {"lining", "local_joint_review", "mount_review"}), "unresolved cross-zone intersection")
    print("Unique pairs still under review", dict(Counter(k for k, _, _ in pairs)))
    write(root / "pinch-summary.csv", "side,size,pose,samples,fingerGapMm,distalGapMm,wireGapMm,maxCableStepMm,maxLittleSlideMm", summary)
    write(root / "review-pairs.csv", "category,first,second,samples,peakPairsCapped1024,frame",
          [[*pair, *row] for pair, row in sorted(pairs.items())])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    verify(parser.parse_args().root)
