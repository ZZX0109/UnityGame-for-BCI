"""Verify and stage one Ofner session (default S02) against Zenodo record 834976. No network access."""
import argparse
from contextlib import ExitStack
import hashlib
import json
from pathlib import Path, PureWindowsPath
import re
import stat
import sys
from tempfile import TemporaryDirectory
import zipfile


def expected_runs(metadata, session, subject=2):
    record = json.loads(metadata.read_text(encoding="utf-8-sig"))
    if record.get("doi") != "10.5281/zenodo.834976":
        raise ValueError("Expected Ofner 2017 Zenodo record 834976")
    kind = {"ME": "execution", "MI": "imagination"}[session]
    names = [f"motor{kind}_subject{subject}_run{n}.gdf" for n in range(1, 11)]
    rows = {}
    for row in record["files"]:
        key = row["key"]
        if key not in names:
            continue
        if (key in rows or type(row["size"]) is not int or not 0 < row["size"] < 128 * 1024**2
                or not re.fullmatch("md5:[a-f0-9]{32}", row["checksum"])):
            raise ValueError(f"Invalid or duplicate metadata for {key}")
        rows[key] = row
    if set(rows) != set(names):
        raise ValueError(f"Zenodo manifest incomplete: {sorted(set(names) - set(rows))}")
    return {name: rows[name] for name in names}


def archive_members(archive, expected):
    selected = {}
    for member in archive.infolist():
        path = PureWindowsPath(member.filename)
        if (path.anchor or ".." in path.parts or ":" in member.filename
                or stat.S_ISLNK(member.external_attr >> 16) or member.flag_bits & 1):
            raise ValueError(f"Unsafe ZIP member {member.filename!r}")
        if member.is_dir() or path.suffix.lower() != ".gdf":
            continue
        if path.name not in expected or path.name in selected:
            raise ValueError(f"Unexpected or duplicate GDF in ZIP: {member.filename}")
        if member.file_size != expected[path.name]["size"]:
            raise ValueError(f"Size mismatch: {member.filename}")
        selected[path.name] = member
    return selected


def copy_checked(stream, target, row):
    md5, sha = hashlib.md5(usedforsecurity=False), hashlib.sha256()
    total = 0
    with target.open("xb") as output:
        while block := stream.read(1024 * 1024):
            total += len(block)
            if total > row["size"]:
                raise ValueError(f"Size exceeds manifest: {target.name}")
            output.write(block)
            md5.update(block)
            sha.update(block)
    if total != row["size"] or f"md5:{md5.hexdigest()}" != row["checksum"]:
        raise ValueError(f"Size or Zenodo MD5 mismatch: {target.name}")
    return {**row, "sha256": sha.hexdigest()}


def verify(metadata, source, out, session, subject=2):
    expected = expected_runs(metadata, session, subject)
    out.mkdir(parents=True, exist_ok=True)
    destination = out / f"S{subject:02d}_{session}"
    if destination.exists() or destination.is_symlink():
        raise FileExistsError(f"Session already exists. Choose a new output directory: {destination}")
    report = dict(session=session, subject=f"S{subject:02d}", dataset="Ofner2017", source=source.name,
                  doi="10.5281/zenodo.834976", license="CC BY 4.0",
                  authors="P. Ofner, A. Schwarz, J. Pereira, G. R. Müller-Putz (2017)",
                  manifest_sha256=hashlib.sha256(metadata.read_bytes()).hexdigest(), files=[])
    with ExitStack() as stack:
        if source.is_dir():
            entries = {key: source / key for key in expected if (source / key).is_file()}
            if any(path.is_symlink() for path in entries.values()):
                raise ValueError("Symlinks are not accepted as recordings")
            open_input = lambda path: path.open("rb")
        else:
            archive = stack.enter_context(zipfile.ZipFile(source))
            entries = archive_members(archive, expected)
            open_input = archive.open
        if missing := sorted(set(expected) - set(entries)):
            raise ValueError(f"Missing runs: {missing}")
        # No archive-supplied path ever becomes an output path. Publish only a
        # complete session after all ten independent hashes have matched.
        temp = stack.enter_context(TemporaryDirectory(dir=out))
        staged = Path(temp) / "session"
        staged.mkdir()
        for key, row in expected.items():
            with open_input(entries[key]) as stream:
                report["files"].append(copy_checked(stream, staged / key, row))
            print(f"Verified {key}", flush=True)
        (staged / "provenance.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        staged.rename(destination)
    return destination


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--metadata", type=Path, required=True, help="Zenodo record 834976 API JSON")
    parser.add_argument("--input", type=Path, required=True, help="Ofner ZIP or directory of original GDFs")
    parser.add_argument("--out", type=Path, required=True, help="Data directory outside Unity")
    parser.add_argument("--subject", type=int, choices=range(1, 16), default=2, help="Ofner subject, default 2")
    parser.add_argument("--session", choices=["ME", "MI"], required=True)
    args = parser.parse_args()
    print(verify(args.metadata, args.input, args.out, args.session, args.subject))


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError, zipfile.BadZipFile) as exc:
        sys.exit(f"ofner_verify: {exc}")
