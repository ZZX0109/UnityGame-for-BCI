"""Explicit opt-in download of CC BY 4.0 input files. Keep cache outside the repository."""

import argparse
import subprocess
import hashlib
import json
from trial import ROOT, DOC
from pathlib import Path


def acquire(dest):
    dest = dest.resolve()
    if dest.is_relative_to(ROOT):
        raise ValueError("external cache required")
    dest.mkdir(exist_ok=True, parents=True)
    for name, (size, sha) in json.loads((DOC / "A/manifest.json").read_text()).items():
        url = (
            "https://archive.ics.uci.edu/static/public/481/emg%2Bdata%2Bfor%2Bgestures.zip"
            if name == "uci.zip"
            else f"https://physionet.org/files/grabmyo/1.0.2/Session{name[7]}/session{name[7]}_participant1/{name}"
        )
        f = dest / name
        if not f.exists():
            subprocess.run(
                [
                    "curl",
                    "--fail",
                    "--location",
                    "--max-time",
                    "120",
                    "--output",
                    str(f),
                    url,
                ],
                check=True,
            )
        if (
            f.stat().st_size != size
            or hashlib.sha256(f.read_bytes()).hexdigest() != sha
        ):
            raise ValueError(name)


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--cc-by-4", action="store_true", required=True)
    ap.add_argument("folder", type=Path)
    acquire(ap.parse_args().folder)
