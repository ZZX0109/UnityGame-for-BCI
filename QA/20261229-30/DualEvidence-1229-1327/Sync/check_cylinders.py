"""Offline cylinder outcomes. Exit 0 if all placed, 1 for missed trials, 2 for incomplete data."""
import argparse
import csv
import itertools
import json
from pathlib import Path


def expected_keys(suites):
    return {
        (suite, hand, str(diameter), str(rep))
        for suite in suites
        for hand, diameter, rep in itertools.product(
            ("Left", "Right"),
            (40, 60) if suite == "BCyl0" else (40, 60, 80),
            range(1, 6 if suite == "BCyl3" else 2),
        )
    }


def audit(rows, matrix_only=False):
    suites = ["BCyl3"] if matrix_only else ["BCyl0", "BCyl1", "BCyl2", "BCyl3"]
    expected = expected_keys(suites)
    seen = set()
    failed = []
    invalid = []
    placed = 0
    for line, row in enumerate(rows, 2):
        suite = row.get("suite", "BCyl3" if matrix_only else "")
        key = (suite, row.get("hand"), row.get("diameter"), row.get("repeat"))
        if key not in expected or key in seen:
            invalid.append(dict(line=line, key=key, error="duplicate or unknown row"))
            continue
        seen.add(key)
        flags = [str(row.get(k, "")).strip().lower() for k in
                 ("success", "interrupted", "observedLift", "ikRejected")]
        if (any(flag not in ("true", "false") for flag in flags)
                or not row.get("result") or not str(row.get("steps", "")).isdigit()):
            invalid.append(dict(line=line, key=key, error="incomplete measurements"))
            continue
        if (row["result"] == "Placed" and int(row["steps"]) > 0 and
                flags == ["true", "false", "true", "false"]):
            placed += 1
        else:
            failed.append(dict(key=key, result=row["result"], steps=row["steps"],
                               interrupted=flags[1], lift=flags[2], ik_rejected=flags[3]))
    missing = sorted(expected - seen)
    status = 2 if invalid or missing else 1 if failed else 0
    return dict(expected=len(expected), placed=placed, failed=failed,
                invalid=invalid, missing=missing, status=status)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path, help="combined cylinders.csv or individual BCyl3 matrix")
    parser.add_argument("--matrix-only", action="store_true", help="only BCyl3, 30 trials")
    args = parser.parse_args()
    with args.csv.open(encoding="utf-8-sig", newline="") as stream:
        summary = audit(csv.DictReader(stream), args.matrix_only)
    print(json.dumps(summary, indent=2))
    return summary["status"]


if __name__ == "__main__":
    raise SystemExit(main())
