"""Re-run the original Imagery state machine and an optional release guard on all saved models."""

import argparse
import csv
import gzip
import io
import shutil
import subprocess
import tempfile
from collections import Counter, defaultdict
from pathlib import Path

from report import DEFAULT, need

HERE = Path(__file__).resolve().parent
CORE = HERE.parents[2] / "Assets/VirtualHand/Experiments/R5Rehab12/Core"


def compile_probe(work):
    for name in ("Imagery.cs", "Lab.cs"):
        shutil.copyfile(CORE / name, work / name)
    shutil.copyfile(HERE / "Neutral.cs.in", work / "Neutral.cs")
    (work / "Neutral.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
        "<TargetFramework>net8.0</TargetFramework><LangVersion>9</LangVersion>"
        "<UseSharedCompilation>false</UseSharedCompilation><TreatWarningsAsErrors>true</TreatWarningsAsErrors>"
        "</PropertyGroup></Project>",
        encoding="utf8",
    )
    subprocess.run(["dotnet", "build", "--nologo", "-v:q"], cwd=work, check=True)
    return ["dotnet", str(work / "bin/Debug/net8.0/Neutral.dll")]


def audit(r, line):
    original, none, reason, actual, blocked, status = line.split(",")
    need(
        original == r["actions_ms"]
        and none == "-1"
        and (reason == "placed") == bool(int(r["placed"]))
        and (reason == "rejected_during_grip") == (r["outcome"] == "held_reject"),
        "original gate",
    )
    times = [int(x) for x in original.split("|") if x]
    releases = times[1::2] if r["contact_ms"] else []
    # Independent check. Search only between the accepted close and that release.
    stop = next(
        (
            b
            for a, b in zip(times[::2], releases)
            if "R" not in r["commands"][(a - 1000) // 200 + 1 : (b - 1000) // 200]
        ),
        -1,
    )
    need(stop == int(blocked), "neutral time")
    if stop < 0:
        need((original, reason) == (actual, status), "unexpected change")
    else:
        need(
            status == "unconfirmed_release"
            and actual == "|".join(str(t) for t in times if t < stop),
            "release was not blocked at source time",
        )
    placed = status == "placed"
    return {
        "n": 1,
        "any_close": int(bool(times)),
        "base_placed": int(r["placed"]),
        "placed": int(placed),
        "base_strict": int(r["strict"]),
        "strict": int(r["strict"]) * int(placed),
        "blocked": int(stop >= 0),
        "base_releases": len(releases),
        "releases": sum(stop < 0 or t < stop for t in releases),
        "held_reject": int(status == "rejected_during_grip"),
    }


def evaluate(runner):
    groups = defaultdict(Counter)
    for exp, expected in [
        ("main", 39360),
        ("transfer", 12288),
        ("factors", 8192),
        ("offsets", 5376),
    ]:
        path = DEFAULT / (("" if exp == "main" else exp + "-") + "trials.csv.gz")
        with gzip.open(path, "rt", encoding="utf8") as f:
            rows = list(csv.DictReader(f))
        need(len(rows) == expected, "incomplete study")
        lines = "".join(
            ",".join((r["commands"], r["offset_mm"], r["arm"])) + "\n" for r in rows
        )
        responses = subprocess.run(
            runner, input=lines, capture_output=True, text=True, check=True
        )
        for r, line in zip(rows, responses.stdout.splitlines(), strict=True):
            key = (exp, r["cohort"], r["kind"], r["model"], r["arm"])
            groups[key].update(audit(r, line))
    stream = io.StringIO()
    out = csv.writer(stream, lineterminator="\n")
    out.writerow(
        ("suite", "cohort", "kind", "model", "arm", *next(iter(groups.values())).keys())
    )
    for key, c in groups.items():
        out.writerow((*key, *c.values()))
    print(
        sum(c["n"] for c in groups.values()), "paired log checks, 6 transition checks"
    )
    return stream.getvalue()


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--write", action="store_true")
    opt = ap.parse_args()
    with tempfile.TemporaryDirectory() as d:
        table = evaluate(compile_probe(Path(d)))
    target = DEFAULT / "neutral.csv"
    if opt.write:
        target.write_text(table, encoding="utf8")
    else:
        need(table == target.read_text(encoding="utf8"), "neutral audit changed")
