"""Reproduce 48 R5.1 synthetic M12 trials and compare geometry-only counterfactuals."""
import argparse
from collections import defaultdict
import csv
import io
import json
from pathlib import Path
import tempfile

from analyze import evidence
from capture import HERE, execute, generate, require, stage

EVIDENCE = HERE.parents[2] / "Docs/R5Rehab12/IntentAudit"


def csv_text(rows):
    data = io.StringIO(newline="")
    writer = csv.DictWriter(data, fieldnames=list(rows[0]), lineterminator="\n")
    writer.writeheader()
    writer.writerows(rows)
    return data.getvalue()


def timeline(cases, decisions):
    steps = defaultdict(list)
    for d in decisions:
        steps[d["subject"]].append([d["sample_ms"], d["command"], d["prediction"],
                                    round(float(d["score"]), 6), d["adopted"], d["holding_after"]])
    fields = ("subject", "offset_mm", "residual_mm", "end_ms", "end_frame", "action_ms",
              "off_phase_ms", "placed", "group", "off_group", "centered_group", "rejects")
    rows = [dict({k: c[k] for k in fields}, steps=steps[c["subject"]]) for c in cases]
    template = (HERE / "timeline.html.in").read_text(encoding="utf-8")
    packed = json.dumps(rows, allow_nan=False, separators=(",", ":")).replace("<", r"\u003c")
    return template.replace("%%DATA%%", packed)


def render(rows, reference):
    cases, decisions, summary = evidence(rows, reference)
    return {
        "index.html": timeline(cases, decisions),
        "cases.csv": csv_text(cases),
        "decisions.csv": csv_text(decisions),
        "summary.json": json.dumps(summary, allow_nan=False, indent=2, sort_keys=True) + "\n",
    }


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("r4_repository", type=Path, help="local repository containing the pinned R4 commit")
    ap.add_argument("--output", type=Path, help="create a new report directory")
    ap.add_argument("--verify", action="store_true", help="compare all four files with checked-in evidence")
    args = ap.parse_args()
    if args.output and args.output.exists() and (not args.output.is_dir() or any(args.output.iterdir())):
        ap.error("--output must be a new or empty directory")
    with tempfile.TemporaryDirectory(prefix="r5-audit-") as folder:
        work = Path(folder)
        reference = stage(args.r4_repository, work)
        generate(work)
        results = execute(work)
    reports = render(results, reference)
    if args.verify:
        for name, text in reports.items():
            require((EVIDENCE / name).read_text(encoding="utf-8") == text, "evidence drift: " + name)
    if args.output:
        args.output.mkdir(parents=True, exist_ok=True)
        for name, text in reports.items():
            with (args.output / name).open("xb") as f:
                f.write(text.encode("utf-8"))
    print(reports["summary.json"], end="")


if __name__ == "__main__":
    main()
