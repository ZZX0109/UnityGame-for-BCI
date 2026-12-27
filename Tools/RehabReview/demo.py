"""Exercise the three real exporters on synthetic fixtures only. No device data required."""
import argparse
import json
import subprocess
import sys
from pathlib import Path

import review


def synthetic_round(key, side, duration, count):
    row = dict(schema="goose-cove/1", input="ExternalHold", round=key, seed=53, groups=0, slots=0,
               stores=0, undos=0, attempts=0, hints=0, interruptions=0, hand=-1, side=side,
               level=1, goal=2, source="W02", policy="Fixed", reach=.46, spacing=.101, lift=.025,
               near=.17, far=.65, ceiling=.17, limitX=.34, belowEyes=.32, scale=.084, id=-1, epoch=1)
    yield dict(row, action="start", seconds=0)
    for i in range(count):
        row.update(attempts=i+1, hand=int(side == "Right"), id=i)
        for j, action in enumerate(("held", "lift", "tray_enter"), 1):
            yield dict(row, action=action, seconds=duration*(4*i+j)/24)
        row.update(stores=i+1, groups=(i+1)//3, slots=(i+1)%3)
        action = "Won" if i == 5 else "Matched" if i == 2 else "Stored"
        yield dict(row, action=action, seconds=duration*(i+1)/6)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--goose", type=Path, required=True, help="Goose Cove project root")
    p.add_argument("--arm", type=Path, required=True, help="Biomechanics project root")
    p.add_argument("--checks", type=Path)
    p.add_argument("--out", type=Path, required=True)
    args = p.parse_args()
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    grip = Path(__file__).resolve().parents[1]/"GripReview"
    goose = args.goose.resolve()/"Tools"/"GooseCove"
    arm = args.arm.resolve()/"Tools"/"BiomechanicsLab"

    def generate(folder, name, *argv, file=None):
        result = subprocess.run([sys.executable, "-B", name, *argv], cwd=folder, check=True,
                                stdout=subprocess.PIPE, timeout=120)
        if file:
            (out/file).write_bytes(result.stdout)

    generate(grip, "grip_review.py", "synthetic.ndjson", "--out", out/"first")
    generate(grip, "stability.py", "--demo", file="windows.json")
    with (out/"game.ndjson").open("x", encoding="utf-8") as f:
        for i, (side, duration, n) in enumerate([("Left", 14, 6), ("Left", 12, 6), ("Left", 12, 2),
                                                ("Right", 15, 6)]):
            for row in synthetic_round(f"demo{i}", side, duration, n):
                print(json.dumps(row), file=f)
    generate(goose, "report.py", out/"game.ndjson", file="rounds.csv")
    generate(arm, "arm_lab.py", "--physics", "--out", out/"arm")
    generate(arm, "arm_lab.py", "--preview", "--physics", "--out", out/"arm-preview")
    groups = [
        *review.first_release(out/"first"/"first-release.json"), *review.stability(out/"windows.json"),
        *review.game(out/"rounds.csv", "synthetic"), *review.arm(out/"arm"/"results.json")]
    if args.checks:
        groups.extend(review.checks(args.checks))
    review.export(out/"overview", groups)
    print(out/"overview"/"index.html")


if __name__ == "__main__":
    main()
