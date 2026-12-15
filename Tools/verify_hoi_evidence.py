"""Verify exported files from four sibling checkouts without starting Unity."""
from pathlib import Path
from hashlib import sha256
import csv
import json
import subprocess
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
out = root / "evidence" / "HOI"
index = json.loads((out / "manifest.json").read_text("utf-8"))
failures = []
count = 0


def verify(path, digest, raw=None):
    global count
    if not path.is_file():
        failures.append(f"missing {path}")
        return
    data = path.read_bytes()
    if raw and sha256(data).hexdigest() == raw:
        count += 1
        return
    if path.suffix in (".csv", ".xml"):
        data = data.replace(b"\r\n", b"\n")
    if sha256(data).hexdigest() != digest:
        failures.append(f"checksum {path}")
    count += 1


for name, proj in index["projects"].items():
    wd = root.parent / name
    if not wd.is_dir():
        failures.append(f"missing sibling checkout {name}")
        continue
    for a, b in [(proj["base"], proj["implementation"]), (proj["implementation"], "HEAD")]:
        if subprocess.run(["git", "merge-base", "--is-ancestor", a, b], cwd=wd).returncode:
            failures.append(f"{name} ancestry {a} {b}")
    for run in proj["tests"]:
        if "xml" not in run:
            continue
        path = wd / ("Evidence" if name == "Driving" else "evidence") / "HOI" / run["xml"]
        verify(path, run["xmlLfSha256"], run["xmlSha256"])
        if path.exists():
            result = ET.parse(path).getroot()
            for key in ("total", "passed", "failed", "skipped"):
                if run.get(key) is not None and result.get(key) != str(run[key]):
                    failures.append(f"{path} count {key}")

for rel, digest in index["artifacts"].items():
    verify(out / rel, digest)
for table, prefix, n in (("tasks", "", 57), ("cases", "T", 24)):
    with (out / (table + ".csv")).open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    if {r["id"] for r in rows} != {f"{prefix}{j:02d}" for j in range(1, n+1)}:
        failures.append(f"incomplete {table}")
    for row in rows:
        if not (out / row["evidence"]).exists():
            failures.append(f"missing {row['evidence']}")
print(f"{count} checksums, {len(failures)} failures")
if failures:
    raise SystemExit("\n".join(failures))
