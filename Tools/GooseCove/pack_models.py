"""Convert the original GooseCove GLB set. This is deliberately NOT a general glTF loader."""
import argparse
import gzip
import json
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
NAMES = ["berry", "frog", "crown", "sailor", "panda", "bow"]
OUT = ROOT / "Assets/GooseCove/Runtime/Resources/GooseCove/Flock.bytes"


def unpack_glb(path):
    raw = path.read_bytes()
    magic, version, size, n, tag = struct.unpack_from("<4sIII4s", raw)
    assert (magic, version, size, tag) == (b"glTF", 2, len(raw), b"JSON")
    data = json.loads(raw[20:20+n])
    primitive, = data["meshes"][0]["primitives"]
    assert primitive["mode"] == 4
    assert all(set(node) <= {"mesh", "name", "children"} for node in data["nodes"])
    binary = memoryview(raw)[28+n:]
    assert raw[24+n:28+n] == b"BIN\0"

    def read(key, expected):
        idx = primitive["indices"] if key == "indices" else primitive["attributes"][key]
        accessor = data["accessors"][idx]
        view = data["bufferViews"][accessor["bufferView"]]
        offset = view.get("byteOffset", 0)
        assert not accessor.get("byteOffset", 0)
        fmt, component, shape = expected
        assert (accessor["componentType"], accessor["type"]) == (component, shape)
        assert view["byteLength"] == struct.calcsize(fmt) * accessor["count"]
        return list(struct.iter_unpack(fmt, binary[offset:offset+view["byteLength"]]))

    vector = ("<fff", 5126, "VEC3")
    points, normals, colors = [read(k, vector) for k in ("POSITION", "NORMAL", "COLOR_0")]
    indices = read("indices", ("<H", 5123, "SCALAR"))
    assert len(points) == len(colors) == len(normals)
    assert max(indices)[0] < len(points)
    result = bytearray(struct.pack("<HH", len(points), len(indices)))
    for (x, y, z), (nx, ny, nz), rgb in zip(points, normals, colors):
        # Fixed diffuse key from above and left, linear to sRGB for the palette.
        shade = .66 + .34 * max(0., .83*ny + .40*nz - .38*nx)
        color = [round(255 * (min(1., c*shade)**(1/2.2))) for c in rgb]
        # +Z in the web viewer points at its camera. Mirror to Unity's -Z.
        # The reflection reverses the mesh winding, corrected below.
        result += struct.pack("<hhhBBB", *(round(v * 30000) for v in (x, y, -z)), *color)
    for i in range(0, len(indices), 3):
        result += struct.pack("<HHH", indices[i][0], indices[i+2][0], indices[i+1][0])
    return result


def validate(raw):
    assert raw[:4] == b"GCV1"
    offset = 4
    for name in NAMES:
        size, count = struct.unpack_from("<HH", raw, offset)
        offset += 4
        assert 0 < size < 10000 and count and count % 3 == 0
        vertices = [struct.unpack_from("<hhh", raw, offset + i*9) for i in range(size)]
        heights = [vertex[1] for vertex in vertices]
        assert min(heights) == 0 and 24000 < max(heights) < 30000
        offset += size * 9
        indices = struct.unpack_from(f"<{count}H", raw, offset)
        assert max(indices) < size
        volume = 0
        for i in range(0, count, 3):
            a, b, c = (vertices[j] for j in indices[i:i+3])
            volume += (a[0]*(b[1]*c[2]-b[2]*c[1]) + a[1]*(b[2]*c[0]-b[0]*c[2])
                       + a[2]*(b[0]*c[1]-b[1]*c[0]))
        assert volume > 0, f"{name} faces point inward"
        offset += count * 2
        print(name, size, "vertices,", count // 3, "triangles")
    assert offset == len(raw)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--models", type=Path, help="regenerate using original 0-berry.glb ... 5-bow.glb")
    args = parser.parse_args()
    if args.models:
        binary = b"GCV1" + b"".join(unpack_glb(args.models / f"{i}-{name}.glb")
                                      for i, name in enumerate(NAMES))
        validate(binary)
        OUT.parent.mkdir(exist_ok=True, parents=True)
        OUT.write_bytes(gzip.compress(binary, compresslevel=9, mtime=0))
    else:
        validate(gzip.decompress(OUT.read_bytes()))
