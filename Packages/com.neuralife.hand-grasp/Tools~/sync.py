"""Verify this source snapshot. Explicit updates read committed blobs from another local checkout."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[1]
LOCK = ROOT / "Tools~/upstream.json"
SOURCE = "Assets/VirtualHand/Scripts/Runtime/Interaction/"


def read_blob(repo, revision, name):
    return subprocess.check_output(["git", "-C", repo, "cat-file", "blob",
                                    revision + ":" + SOURCE + name])


def digest(data):
    return {name: sha256(body).hexdigest() for name, body in sorted(data.items())}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, help="Local checkout containing the source revision")
    parser.add_argument("--update", metavar="FULL_COMMIT", help="Replace the pinned snapshot")
    args = parser.parse_args()
    lock = json.loads(LOCK.read_text(encoding="utf8"))
    paths = {name: ROOT / "Runtime" / name for name in lock["sha256"]}
    if any(not p.resolve().is_relative_to(ROOT / "Runtime") for p in paths.values()):
        raise SystemExit("Unexpected path in snapshot")
    files = {name: path.read_bytes() for name, path in paths.items()}
    if digest(files) != lock["sha256"]:
        raise SystemExit("Snapshot drift. Review local changes before updating.")
    revision = args.update or lock["commit"]
    if not re.fullmatch("[a-f0-9]{40}", revision) or (args.update and not args.repo):
        parser.error("Updates require --repo and the complete 40-character commit ID.")
    if args.repo:
        upstream = {name: read_blob(args.repo, revision, name) for name in paths}
        if args.update:
            if any(name.endswith(".meta") and body != files[name] for name, body in upstream.items()):
                raise SystemExit("Upstream metadata changed. Review asset identity first.")
            for name, path in paths.items():
                if upstream[name] != files[name]:
                    path.write_bytes(upstream[name])
            lock.update(commit=revision, sha256=digest(upstream))
            LOCK.write_bytes((json.dumps(lock, indent=2) + "\n").encode())
        elif upstream != files:
            raise SystemExit("Committed source does not match the embedded snapshot.")
    print(revision, len(files), "verified source and metadata files")


if __name__ == "__main__":
    main()
