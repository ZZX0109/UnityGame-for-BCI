"""Inventory explicit R3C directories only. No recursive search or array deserialization."""
import argparse
import hashlib
import json
from pathlib import Path


def manifest(kind):
    if kind == "retest":
        return {"audit.json": None, "trials.csv": ("audit.json", "outputs", "trials.csv"),
                "segments.csv": ("audit.json", "outputs", "segments.csv")}
    if kind != "root":
        raise ValueError("Expected root or retest")
    files = {"locked/protocol.json": None, "locked/summary.json": None, "test/summary.json": None,
             "margin.json": ("locked/protocol.json", "margins"),
             "ref-7.json": ("locked/protocol.json", "validation"), "ref-9.json": None}
    for s in range(1, 16):
        folder = f"bank/S{s:02d}/"
        files[f"base{s}.npz"] = ("margin.json", "files", str(s))
        files[folder + "dev.json"] = ("margin.json", "dev", str(s))
        files[folder + "test.json"] = None
        for split in (7, 9):
            files[f"ref{s}-{split}.npz"] = (f"ref-{split}.json", str(s))
        for run in range(1, 11):
            source = folder + ("dev.json" if run <= 8 else "test.json")
            files[folder + f"{run}.npz"] = (source, "digests", str(run))
    return files


def inspect(root, kind):
    if not root.is_dir():
        raise ValueError("Choose an existing directory")
    root = root.resolve(strict=True)
    files = manifest(kind)
    digests, metadata, issues = {}, {}, {}
    for name in files:
        try:
            file = root / name
            if file.resolve() != file or not file.is_file():
                issues[name] = "missing_or_link"
                continue
            if not file.stat().st_size:
                issues[name] = "empty"
                continue
            with file.open("rb") as stream:
                digests[name] = hashlib.file_digest(stream, "sha256").hexdigest()
            if name.endswith(".json"):
                data = json.loads(file.read_text(encoding="utf-8-sig"))
                if not isinstance(data, dict) or not data:
                    raise ValueError()
                metadata[name] = data
        except (OSError, ValueError, RuntimeError):
            issues[name] = "unreadable_or_invalid"
    checked = 0
    for name, lookup in files.items():
        if not lookup or name in issues:
            continue
        try:
            expected = metadata[lookup[0]]
            for field in lookup[1:]:
                expected = expected[field]
        except (KeyError, TypeError):
            issues[name] = "no_reference"
            continue
        if expected != digests[name]:
            issues[name] = "changed"
        else:
            checked += 1
    return dict(kind=kind, expected_files=len(files), matching_digests=checked, issues=issues,
                inventory_complete=not issues, scientific_validation=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("kind", choices=("retest", "root"))
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    report = inspect(args.directory, args.kind)
    print(json.dumps(report, indent=2))
    raise SystemExit(0 if report["inventory_complete"] else 1)
