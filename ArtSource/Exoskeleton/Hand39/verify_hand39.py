"""Check the pinned Hand39 archive. Optional output must be a new directory."""
import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import struct
import zipfile

NAME = "Neuralife_B_Exo_Starter_20261229.zip"
EXPECTED = "e9d76d8348dde3e621011487131d119f490e8b0012cb35e12218193ae4680d66"


def check(ok, reason):
    if not ok:
        raise ValueError(reason)


def verify(archive):
    raw = archive.read_bytes()
    check(hashlib.sha256(raw).hexdigest() == EXPECTED, "ZIP SHA-256 mismatch")
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        names = z.namelist()
        check(len(names) == len(set(names)) == 9, "Unexpected member count")
        files = {name: z.read(name) for name in names}
    checks = files["SHA256SUMS.txt"].decode("utf-8").splitlines()
    manifest = dict(reversed(line.split("  ", 1)) for line in checks)
    check(set(manifest) == set(files) - {"SHA256SUMS.txt"}, "Incomplete manifest")
    for name, digest in manifest.items():
        check(hashlib.sha256(files[name]).hexdigest() == digest, name)
    rows = list(csv.DictReader(io.StringIO(files["Model/parts.csv"].decode("utf-8-sig"))))
    meta = json.loads(files["Model/hand_parts.json"])
    glb = files["Model/hand_preview_m.glb"]
    magic, version, size, length, kind = struct.unpack_from("<4sIII4s", glb)
    check((magic, version, size, kind) == (b"glTF", 2, len(glb), b"JSON"), "GLB header")
    doc = json.loads(glb[20:20 + length])
    nodes = {node["name"]: node for node in doc["nodes"]}
    parts = {part["name"]: part for part in meta["instances"]}
    check(len(rows) == len(nodes) == len(parts) == len(doc["nodes"]) ==
          len(meta["instances"]) == 39, "Expected 39 unique instances")
    check({r["instance"] for r in rows} == set(parts) == set(nodes), "Instance IDs")
    total = 0
    for row in rows:
        name = row["instance"]
        node = nodes[name]
        part = parts[name]
        check(node["extras"]["sourcePath"] == part["ids"], "Wrong path: " + name)
        mesh = doc["meshes"][node["mesh"]]
        indices = sum(doc["accessors"][p["indices"]]["count"] for p in mesh["primitives"])
        check(indices == 3 * int(row["triangles"]) == 3 * part["triangles"], name)
        total += part["triangles"]
    check(total == meta["triangles"] == 156186, "Triangle count")
    check(len({v["ids"][-1] for v in parts.values()}) == 26, "Source mesh count")
    return files


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, help="Extract to a new directory")
    args = parser.parse_args()
    files = verify(Path(__file__).with_name(NAME))
    print("OK: ZIP SHA-256, 8 payload hashes, 39 instances, 26 source mesh IDs, 156186 triangles")
    if args.out is not None:
        root = args.out.resolve()
        root.mkdir(parents=True, exist_ok=False)
        for name, data in files.items():
            path = (root / name).resolve()
            check(root in path.parents, "Path outside destination")
            path.parent.mkdir(parents=True, exist_ok=True)
            with path.open("xb") as f:
                f.write(data)
        print("Extracted:", root)


if __name__ == "__main__":
    main()
