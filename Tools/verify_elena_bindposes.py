"""Compare the source GLB inverse binds with the Unity export for both hands."""

import argparse
import hashlib
import json
import math
import struct
from functools import lru_cache
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
EXPORT = ROOT / "Assets/VirtualHand/Exports/ElenaSkeleton"
TOLERANCE = 1e-5


def multiply(a, b):
    return tuple(sum(a[row * 4 + k] * b[k * 4 + column] for k in range(4))
                 for row in range(4) for column in range(4))


def max_error(a, b):
    return max(abs(x - y) for x, y in zip(a, b, strict=True))


def row_major(column_major):
    return tuple(column_major[column * 4 + row]
                 for row in range(4) for column in range(4))


def node_matrix(node):
    if "matrix" in node:
        return row_major(node["matrix"])
    x, y, z, w = node.get("rotation", (0, 0, 0, 1))
    norm = math.sqrt(x*x + y*y + z*z + w*w)
    x, y, z, w = x/norm, y/norm, z/norm, w/norm
    sx, sy, sz = node.get("scale", (1, 1, 1))
    tx, ty, tz = node.get("translation", (0, 0, 0))
    return (
        (1-2*(y*y+z*z))*sx, 2*(x*y-z*w)*sy, 2*(x*z+y*w)*sz, tx,
        2*(x*y+z*w)*sx, (1-2*(x*x+z*z))*sy, 2*(y*z-x*w)*sz, ty,
        2*(x*z-y*w)*sx, 2*(y*z+x*w)*sy, (1-2*(x*x+y*y))*sz, tz,
        0, 0, 0, 1,
    )


@lru_cache(maxsize=None)
def source_skin(path, mesh_node_name):
    data = path.read_bytes()
    magic, version, length = struct.unpack_from("<4sII", data)
    if magic != b"glTF" or version != 2 or length != len(data):
        raise ValueError(f"Invalid GLB header in {path}")
    json_size, json_type = struct.unpack_from("<I4s", data, 12)
    bin_size, bin_type = struct.unpack_from("<I4s", data, 20 + json_size)
    binary_start = 28 + json_size
    if json_type != b"JSON" or bin_type != b"BIN\x00" or binary_start + bin_size > length:
        raise ValueError(f"Missing or incomplete GLB chunks in {path}")
    gltf = json.loads(data[20:20 + json_size])
    nodes = gltf["nodes"]
    matches = [i for i, node in enumerate(nodes)
               if node.get("name") == mesh_node_name and "skin" in node]
    if len(matches) != 1:
        raise ValueError(f"Expected one skinned mesh node named {mesh_node_name}")
    mesh_index = matches[0]
    skin = gltf["skins"][nodes[mesh_index]["skin"]]
    accessor = gltf["accessors"][skin["inverseBindMatrices"]]
    view = gltf["bufferViews"][accessor["bufferView"]]
    if (accessor["type"] != "MAT4" or accessor["componentType"] != 5126
            or "sparse" in accessor or view["buffer"] != 0
            or accessor["count"] != len(skin["joints"])):
        raise ValueError("Expected dense embedded float32 inverse binds in joint order")
    offset = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    stride = view.get("byteStride", 64)
    parents = {child: i for i, node in enumerate(nodes) for child in node.get("children", [])}

    @lru_cache(maxsize=None)
    def world(index):
        local = node_matrix(nodes[index])
        return multiply(world(parents[index]), local) if index in parents else local

    output = []
    for i, index in enumerate(skin["joints"]):
        begin = offset + i * stride
        if begin + 64 > min(bin_size, view.get("byteOffset", 0) + view["byteLength"]):
            raise ValueError("Inverse-bind accessor extends beyond its buffer view")
        source = row_major(struct.unpack_from("<16f", data, binary_start + begin))
        # glTFast ConvertMatricesJob changes handedness with H * B * H.
        sign = (-1, 1, 1, 1)
        unity = tuple(source[r * 4 + c] * sign[r] * sign[c]
                      for r in range(4) for c in range(4))
        # This uses the GLB's authored default node transforms, independently
        # of the prefab and of Unity's exported reference matrices.
        default_error = max_error(multiply(world(index), source), world(mesh_index))
        output.append((index, nodes[index]["name"], unity, default_error))
    return output


def compare():
    manifest = json.loads((EXPORT / "Elena_AssetManifest.json").read_text(encoding="utf-8"))
    for asset in manifest["source_assets"]:
        digest = hashlib.sha256((ROOT / asset["path"]).read_bytes()).hexdigest()
        if digest != asset["sha256"]:
            raise ValueError(f"Asset SHA-256 mismatch for {asset['path']}")

    inventory = json.loads((EXPORT / "Elena_SkinningBindings.json").read_text(encoding="utf-8"))
    rows = []
    for hand in inventory["hands"]:
        for renderer in hand["renderers"]:
            renderer_path = renderer["RendererPath"]
            source = source_skin(ROOT / renderer["MeshAssetPath"], renderer_path.split("/")[-1])
            if len(source) != len(renderer["Bones"]) or len(source) != len(renderer["Bindposes"]):
                raise ValueError(f"Renderer joint count mismatch for {renderer_path}")
            for i, (binding, (node, bone, expected, source_default_error)) in enumerate(
                    zip(renderer["Bindposes"], source, strict=True)):
                if (binding["BoneIndex"] != i or binding["BonePath"] != renderer["Bones"][i]
                        or binding["BonePath"].split("/")[-1] != bone):
                    raise ValueError(f"Indexed GLB joint mismatch at {renderer_path}[{i}]")
                unity_raw = tuple(value[0] for value in struct.iter_unpack(
                    "<f", struct.pack("<16f", *binding["RawBindPose"])))
                if unity_raw != expected:
                    raise ValueError(f"Raw Unity bind differs from GLB at {renderer_path}[{i}]")
                current = multiply(binding["BoneCurrentWorldToLocal"],
                                   binding["RendererCurrentLocalToWorld"])
                reference_error = max_error(current, binding["ReferenceBindPose"])
                if reference_error > TOLERANCE:
                    raise ValueError(f"Stored current reference mismatch at {renderer_path}[{i}]")
                rows.append({
                    "hand": hand["hand_side"],
                    "renderer": renderer_path,
                    "bone_index": i,
                    "bone_path": binding["BonePath"],
                    "source_gltf_node_index": node,
                    "raw_matrix_sha256": binding["RawMatrixSha256"],
                    "source_inverse_bind_float32_match": True,
                    "source_default_node_closure_max_abs_error": source_default_error,
                    "source_default_is_bind_at_tolerance": source_default_error <= TOLERANCE,
                    "current_prefab_bind_max_abs_error": max_error(current, unity_raw),
                    "current_prefab_residual_category": binding["DivergenceClassification"],
                })
    if len(rows) != 138 or {row["hand"] for row in rows} != {"Left", "Right"}:
        raise ValueError("Expected 138 indexed binds across both Elena hands")
    return rows, len(manifest["source_assets"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="Optional JSON evidence path")
    args = parser.parse_args()
    rows, asset_count = compare()
    evidence = {
        "absolute_tolerance": TOLERANCE,
        "source_asset_sha256_verified_count": asset_count,
        "source_inverse_binds_verified": len(rows),
        "source_default_node_closures_at_tolerance": sum(
            row["source_default_is_bind_at_tolerance"] for row in rows),
        "current_prefab_binds_at_tolerance": sum(
            row["current_prefab_bind_max_abs_error"] <= TOLERANCE for row in rows),
    }
    if args.output:
        args.output.write_text(json.dumps({**evidence, "bindings": rows}, indent=2) + "\n",
                               encoding="utf-8", newline="\n")
    print(json.dumps(evidence, indent=2))


if __name__ == "__main__":
    main()
