#!/usr/bin/env python3
"""Read-only audit of Elena GLB skin weights and control-channel coverage.

This checks source GLB accessors. It does not load Unity assets, evaluate an
imported Mesh/BoneWeight array, or claim a BakeMesh runtime measurement.
Only Python's standard library is required.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import json
import struct
from collections import Counter
from pathlib import Path
from typing import Any


COMPONENTS = {
    5120: ("b", 1),
    5121: ("B", 1),
    5122: ("h", 2),
    5123: ("H", 2),
    5125: ("I", 4),
    5126: ("f", 4),
}
TYPE_WIDTHS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
FINGER_PREFIXES = ("index_", "thumb_", "middle_", "ring_", "pinky_")


def load_glb(path: Path) -> tuple[dict[str, Any], bytes]:
    data = path.read_bytes()
    if len(data) < 20:
        raise ValueError("file is too short to be a GLB")
    magic, version, declared_length = struct.unpack_from("<III", data, 0)
    if magic != 0x46546C67 or version != 2 or declared_length != len(data):
        raise ValueError("invalid GLB v2 header or declared length")

    document = None
    binary = None
    offset = 12
    while offset < len(data):
        if offset + 8 > len(data):
            raise ValueError("truncated GLB chunk header")
        chunk_length, chunk_type = struct.unpack_from("<II", data, offset)
        offset += 8
        end = offset + chunk_length
        if end > len(data):
            raise ValueError("truncated GLB chunk payload")
        chunk = data[offset:end]
        offset = end
        if chunk_type == 0x4E4F534A:
            document = json.loads(chunk.rstrip(b" \t\r\n\0"))
        elif chunk_type == 0x004E4942:
            binary = chunk

    if document is None or binary is None:
        raise ValueError("GLB must contain JSON and BIN chunks")
    return document, binary


def read_accessor(document: dict[str, Any], binary: bytes, index: int) -> list[tuple[Any, ...]]:
    accessor = document["accessors"][index]
    if "sparse" in accessor:
        raise ValueError("sparse accessors are not supported by this audit")
    view = document["bufferViews"][accessor["bufferView"]]
    if view.get("buffer", 0) != 0:
        raise ValueError("only the GLB binary buffer is supported")

    component_format, component_size = COMPONENTS[accessor["componentType"]]
    width = TYPE_WIDTHS[accessor["type"]]
    packed_size = component_size * width
    stride = view.get("byteStride", packed_size)
    base = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    rows: list[tuple[Any, ...]] = []

    for row in range(accessor["count"]):
        values = struct.unpack_from(
            "<" + component_format * width,
            binary,
            base + row * stride,
        )
        if accessor.get("normalized", False):
            if component_format in ("B", "H"):
                maximum = (1 << (component_size * 8)) - 1
                values = tuple(value / maximum for value in values)
            elif component_format in ("b", "h"):
                maximum = (1 << (component_size * 8 - 1)) - 1
                values = tuple(max(-1.0, value / maximum) for value in values)
        rows.append(values)
    return rows


def bone_names(document: dict[str, Any], skin: dict[str, Any]) -> list[str]:
    return [document["nodes"][node_index].get("name", "") for node_index in skin["joints"]]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mesh", type=Path, help="path to ElenaHand_R.glb")
    parser.add_argument("--rig-mapping", type=Path, help="optional Elena_Rig_Mapping.csv")
    parser.add_argument("--output", type=Path, help="write compact JSON evidence")
    args = parser.parse_args()

    document, binary = load_glb(args.mesh)
    skins = document.get("skins", [])
    if len(skins) != 1:
        raise ValueError(f"expected one skin, found {len(skins)}")
    names = bone_names(document, skins[0])

    candidate_palm = {i for i, name in enumerate(names) if name.startswith("hand.R.001")}
    anatomical_hand = {i for i, name in enumerate(names) if name.startswith("hand.R_02")}
    pulse_joint = {i for i, name in enumerate(names) if name.startswith("pulse.R_01")}
    fingers = {i for i, name in enumerate(names) if name.startswith(FINGER_PREFIXES)}

    candidate_mask: set[int] = set()
    weight_aware_candidate_mask: set[int] = set()
    hand_pulse_mask: set[int] = set()
    positive_vertices_by_joint: Counter[int] = Counter()
    weight_sum_by_joint: Counter[int] = Counter()
    primitive_summaries: list[dict[str, Any]] = []
    global_vertex = 0
    weight_sets: set[str] = set()

    for mesh_index, mesh in enumerate(document.get("meshes", [])):
        for primitive_index, primitive in enumerate(mesh.get("primitives", [])):
            attributes = primitive.get("attributes", {})
            if "JOINTS_0" not in attributes or "WEIGHTS_0" not in attributes:
                continue

            joints = read_accessor(document, binary, attributes["JOINTS_0"])
            weights = read_accessor(document, binary, attributes["WEIGHTS_0"])
            if len(joints) != len(weights):
                raise ValueError("JOINTS_0 and WEIGHTS_0 counts differ")

            joint_sets = [(joints, weights)]
            if "JOINTS_1" in attributes and "WEIGHTS_1" in attributes:
                joint_sets.append((
                    read_accessor(document, binary, attributes["JOINTS_1"]),
                    read_accessor(document, binary, attributes["WEIGHTS_1"]),
                ))
            weight_sets.update(
                f"JOINTS_{set_index}/WEIGHTS_{set_index}"
                for set_index in range(len(joint_sets))
            )

            primitive_candidate = 0
            primitive_weight_aware = 0
            for local_vertex in range(len(joints)):
                vertex = global_vertex + local_vertex
                positive: set[int] = set()
                for joint_rows, weight_rows in joint_sets:
                    for joint_index, weight in zip(joint_rows[local_vertex], weight_rows[local_vertex]):
                        if weight > 0:
                            positive.add(int(joint_index))
                            weight_sum_by_joint[int(joint_index)] += float(weight)
                for joint_index in positive:
                    positive_vertices_by_joint[joint_index] += 1

                source_slots = joints[local_vertex]
                source_weights = weights[local_vertex]
                has_candidate_palm = any(
                    joint in candidate_palm and weight > 0
                    for joint, weight in zip(source_slots, source_weights)
                )
                has_finger_weight = any(
                    joint in fingers and weight > 0
                    for joint, weight in zip(source_slots, source_weights)
                )
                # Mirror the candidate's four source JOINTS_0 slots: palm
                # requires positive weight, while finger slots are index-only.
                has_candidate_finger_slot = any(joint in fingers for joint in source_slots)
                if has_candidate_palm and has_candidate_finger_slot:
                    candidate_mask.add(vertex)
                    primitive_candidate += 1
                if has_candidate_palm and has_finger_weight:
                    weight_aware_candidate_mask.add(vertex)
                    primitive_weight_aware += 1
                if any(joint in anatomical_hand for joint in positive) and any(
                    joint in pulse_joint for joint in positive
                ):
                    hand_pulse_mask.add(vertex)

            primitive_summaries.append({
                "mesh_index": mesh_index,
                "primitive_index": primitive_index,
                "vertex_count": len(joints),
                "attributes": sorted(attributes),
                "candidate_rule_mask_count": primitive_candidate,
                "positive_weight_candidate_mask_count": primitive_weight_aware,
            })
            global_vertex += len(joints)

    control_coverage = None
    if args.rig_mapping:
        required_columns = {
            "HandSide", "JointId", "ControlChannel", "BonePath", "ConfidenceOrStatus"
        }
        with args.rig_mapping.open("r", encoding="utf-8-sig", newline="") as stream:
            reader = csv.DictReader(stream)
            missing_columns = required_columns - set(reader.fieldnames or [])
            if missing_columns:
                raise ValueError(f"rig mapping is missing columns: {sorted(missing_columns)}")
            mapped_rows = []
            for row in reader:
                channel_text = (row.get("ControlChannel") or "").strip()
                if not channel_text:
                    continue
                bone_path = (row.get("BonePath") or "").strip()
                bone_name = bone_path.rsplit("/", 1)[-1]
                matches = [i for i, name in enumerate(names) if name == bone_name]
                slot = matches[0] if len(matches) == 1 else None
                mapped_rows.append({
                    "hand_side": (row.get("HandSide") or "").strip(),
                    "joint_id": (row.get("JointId") or "").strip(),
                    "control_channel": int(channel_text),
                    "bone_path": bone_path,
                    "bone_name": bone_name,
                    "skin_joint_slot": slot,
                    "skin_joint_match_count": len(matches),
                    "direct_positive_weight_vertex_count": (
                        positive_vertices_by_joint[slot] if slot is not None else None
                    ),
                    "direct_weight_sum": (
                        round(weight_sum_by_joint[slot], 8) if slot is not None else None
                    ),
                    "mapping_status": (row.get("ConfidenceOrStatus") or "").strip(),
                })
        mapped_rows.sort(key=lambda row: (
            row["hand_side"], row["control_channel"], row["joint_id"], row["bone_name"]
        ))
        channels_by_side: dict[str, set[int]] = {}
        for row in mapped_rows:
            channels_by_side.setdefault(row["hand_side"], set()).add(row["control_channel"])
        control_coverage = {
            "mapping_file": args.rig_mapping.name,
            "mapping_sha256": hashlib.sha256(args.rig_mapping.read_bytes()).hexdigest(),
            "binding_row_count": len(mapped_rows),
            "unique_channels_by_side": {
                side: len(channels) for side, channels in sorted(channels_by_side.items())
            },
            "unresolved_skin_joint_binding_count": sum(
                row["skin_joint_match_count"] != 1 for row in mapped_rows
            ),
            "bindings": mapped_rows,
        }

    selected_bones = sorted(candidate_palm | anatomical_hand | pulse_joint | fingers)
    result = {
        "schema": "neuralife.elena-gltf-skinning-audit/1.1.0",
        "source_asset": args.mesh.name,
        "source_sha256": hashlib.sha256(args.mesh.read_bytes()).hexdigest(),
        "glb_version": 2,
        "skin_count": len(skins),
        "skin_joint_count": len(names),
        "mesh_count": len(document.get("meshes", [])),
        "primitive_count_with_skin_weights": len(primitive_summaries),
        "vertex_count": global_vertex,
        "weight_sets": sorted(weight_sets),
        "candidate_palm_prefix": "hand.R.001",
        "candidate_palm_joint_matches": [
            {"slot": i, "name": names[i], "positive_weight_vertex_count": positive_vertices_by_joint[i]}
            for i in sorted(candidate_palm)
        ],
        "candidate_finger_joint_count": len(fingers),
        "candidate_rule_mask_count": len(candidate_mask),
        "positive_weight_candidate_mask_count": len(weight_aware_candidate_mask),
        "candidate_rule_false_positive_count": len(candidate_mask - weight_aware_candidate_mask),
        "anatomical_hand_joint_matches": [
            {"slot": i, "name": names[i], "positive_weight_vertex_count": positive_vertices_by_joint[i]}
            for i in sorted(anatomical_hand)
        ],
        "pulse_joint_matches": [
            {"slot": i, "name": names[i], "positive_weight_vertex_count": positive_vertices_by_joint[i]}
            for i in sorted(pulse_joint)
        ],
        "positive_weight_hand_pulse_overlap_count": len(hand_pulse_mask),
        "skin_joint_weight_coverage": [
            {
                "slot": slot,
                "name": name,
                "positive_weight_vertex_count": positive_vertices_by_joint[slot],
                "weight_sum": round(weight_sum_by_joint[slot], 8),
            }
            for slot, name in enumerate(names)
        ],
        "control_channel_skin_coverage": control_coverage,
        "primitives": primitive_summaries,
        "measurement_scope": "GLB JOINTS/WEIGHTS source accessors only; Unity-imported BoneWeight and BakeMesh were not measured.",
    }
    rendered = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(rendered, encoding="utf-8")
    print(rendered, end="")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
