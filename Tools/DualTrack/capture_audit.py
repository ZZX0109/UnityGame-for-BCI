"""Audit HOI capture pauses and check deferred OBJ writes, without altering trace results."""
from __future__ import annotations

import argparse
from collections import Counter
import json
import math
from pathlib import Path


def mesh_counts(path: Path):
    vertices = faces = 0
    with path.open(encoding="utf-8-sig") as stream:
        for number, row in enumerate(stream, 1):
            kind, *values = row.split()
            if kind == "v" and len(values) == 3 and all(math.isfinite(float(x)) for x in values):
                vertices += 1
            elif kind == "f" and len(values) == 3 and all(1 <= int(i) <= vertices for i in values):
                faces += 1
            else:
                raise ValueError(f"invalid geometry in {path.name} line {number}")
    if not vertices or not faces:
        raise ValueError(f"empty mesh {path.name}")
    return vertices, faces


def audit(folder: Path):
    times, objects, owners, masks, costs = {}, {}, {}, {}, []
    for row in events(folder):
        step = row.get("step")
        if row.get("kind") == "input":
            if step in times or not math.isfinite(row["receivedS"]):
                raise ValueError(f"invalid clock at step {step}")
            times[step] = row["receivedS"]
            objects[step] = {str(x) for x in row["targets"]}
        elif row.get("kind") == "skin":
            owners.setdefault(step, set())
            masks.setdefault(step, set())
            if row["held"] and row["generation"] > 0:
                owners[step].add((row["id"], row["generation"]))
            if row["mask"]:
                masks[step].add(row["id"])
        elif row.get("kind") == "capture_cost":
            costs.append(row)
    counts = Counter()
    report = []
    for record in costs:
        step = record["step"]
        key = record["key"]
        if Path(key).name != key or step not in times:
            raise ValueError(f"unmatched capture at step {step}")
        for suffix in objects[step] | {"Left", "Right"}:
            if not suffix.isdecimal() and suffix not in ("Left", "Right"):
                raise ValueError("unexpected target")
            mesh = folder / "captures" / f"{key}-{suffix}.obj"
            v, f = mesh_counts(mesh)
            counts.update(meshes=1, vertices=v, faces=f)
        gap = released = touching = None
        if step + 1 in times:
            gap = (times[step + 1] - times[step]) * 1000
            if gap < 0:
                raise ValueError(f"backwards clock after {key}")
            if step in owners and step + 1 in owners:
                released = sorted(owners[step] - owners[step + 1])
                touching = sorted(i for i, _ in released if i in masks[step + 1])
        report.append(dict(step=step, key=key, elapsed_ms=1000*(record["end"]-record["begin"]),
                           mesh_main_ms=record["meshMs"], next_input_ms=gap,
                           released=released, still_touching=touching))
    if not report:
        raise ValueError(f"no capture evidence in {folder.name}")
    return dict(session=folder.name, totals=dict(counts), captures=report)


def events(folder):
    with (folder / "events.ndjson").open(encoding="utf-8-sig") as stream:
        for line in stream:
            if '"kind":"render"' not in line:
                yield json.loads(line)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sessions", type=Path, nargs="+")
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    result = [audit(path) for path in args.sessions]
    with args.out.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, indent=2, allow_nan=False)
