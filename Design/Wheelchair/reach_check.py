"""Offline indoor-3 layout check. Distances are necessary reach, never grasp evidence."""
import argparse
import csv
import json
import math
from pathlib import Path


def inspect_trial(folder, shoulder, reach):
    session = json.loads((folder / "session.json").read_text(encoding="utf-8-sig"))
    if session["scene_version"] != "indoor-3":
        raise ValueError("Only indoor-3 table layout supported")

    def rows(name):
        with (folder / name).open(encoding="utf-8-sig") as stream:
            for row in csv.DictReader(stream):
                if row["trial_id"] != session["trial_id"]:
                    raise ValueError("Mixed trial IDs")
                yield row

    # Proposed 90 mm high cylinder, 100 mm behind the near edge, toward the right.
    height = session["chair_profile"]["tableHeight"] + .045
    samples = {r["t_us"]: r for r in rows("drive.csv")}
    for e in rows("events.csv"):
        event = e["event_type"]
        if event not in ("park", "docked", "dock_cancelled"):
            continue
        r = samples[e["t_us"]]
        yaw = math.radians(float(r["yaw_deg"]))
        c, s = math.cos(yaw), math.sin(yaw)
        x, y, z = shoulder
        world = (float(r["x_m"]) + c*x + s*z, y, float(r["z_m"]) - s*x + c*z)
        distances = [math.dist(world, (2.10, height, target)) for target in (4.40, 4.20)]
        candidate = (event == "docked" and r["authorized"] == "False" and
                     r["valid"] == "True" and max(distances) <= reach)
        print(e["t_us"], event, "cup/pad mm", *(round(d*1000) for d in distances),
              "candidate", candidate)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--shoulder", nargs=3, type=float, required=True, help="axle-local XYZ metres")
    parser.add_argument("--reach", type=float, required=True, help="shoulder to grasp centre metres")
    args = parser.parse_args()
    if not all(map(math.isfinite, [*args.shoulder, args.reach])) or args.reach <= 0:
        parser.error("Expected finite coordinates and positive reach")
    inspect_trial(args.folder, args.shoulder, args.reach)
