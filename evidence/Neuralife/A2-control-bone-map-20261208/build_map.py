#!/usr/bin/env python3
"""Build a source-derived bilateral control-to-bone/axis map for Elena FF."""

import csv
import gzip
import hashlib
import json
import math
import re
import subprocess
from pathlib import Path


ROOT = Path(__file__).resolve().parents[3]
OUT = Path(__file__).resolve().parent
PROFILE = ROOT / "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset"
PROFILE_META = ROOT / "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset.meta"
DRIVER = ROOT / "Assets/VirtualHand/Scripts/Runtime/HandRigDriver.cs"
LEFT_PREFAB = ROOT / "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab"
RIGHT_PREFAB = ROOT / "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab"
TRACE_GZ = ROOT / "evidence/Neuralife/A6-non-target-position-20261208/motion-trace.json.gz"
TRACE_RUN = ROOT / "evidence/Neuralife/A6-non-target-position-20261208/playmode.run.json"
TRACE_INTEGRITY = ROOT / "evidence/Neuralife/A6-non-target-position-20261208/motion-trace.integrity.json"
SKELETON_EXPORT = ROOT / "Assets/VirtualHand/Exports/ElenaSkeleton"
SKELETON_MANIFEST = SKELETON_EXPORT / "Elena_AssetManifest.json"
SKINNING_BINDINGS = SKELETON_EXPORT / "Elena_SkinningBindings.json"
MAPPING_SOURCE_COMMIT = "34da1ca85d51a718e18f111e78d2e8012b9ecfc0"

CHANNELS = [
    "Thumb.CMC.flexion", "Thumb.MCP.flexion", "Thumb.IP.flexion", "Thumb.opposition",
    "Index.MCP.flexion", "Index.PIP.flexion", "Index.DIP.flexion", "Index.spread",
    "Middle.MCP.flexion", "Middle.PIP.flexion", "Middle.DIP.flexion", "Middle.spread",
    "Ring.MCP.flexion", "Ring.PIP.flexion", "Ring.DIP.flexion", "Ring.spread",
    "Little.MCP.flexion", "Little.PIP.flexion", "Little.DIP.flexion", "Little.spread",
]
FINGERS = ["index", "middle", "ring", "pinky"]
SIDES = [("Left", "trace:sides[Left]"), ("Right", "trace:sides[Right]")]
LANDMARK_SEGMENTS = [
    ("Thumb", "thumb_base", "thumb_01"),
    ("Thumb", "thumb_01", "thumb_02"),
    ("Thumb", "thumb_02", "thumb_03"),
    ("Thumb", "thumb_03", "thumb_03.R_end"),
    ("Index", "index_base", "index_01"),
    ("Index", "index_01", "index_02"),
    ("Index", "index_02", "index_03"),
    ("Index", "index_03", "index_03.R_end"),
    ("Middle", "middle_base", "middle_01"),
    ("Middle", "middle_01", "middle_02"),
    ("Middle", "middle_02", "middle_03"),
    ("Middle", "middle_03", "middle_03.R_end"),
    ("Ring", "ring_base", "ring_01"),
    ("Ring", "ring_01", "ring_02"),
    ("Ring", "ring_02", "ring_03"),
    ("Ring", "ring_03", "ring_03.R_end"),
    ("Little", "pinky_base", "pinky_01"),
    ("Little", "pinky_01", "pinky_02"),
    ("Little", "pinky_02", "pinky_03"),
    ("Little", "pinky_03", "pinky_03.R_end"),
]


def sha256_bytes(data):
    return hashlib.sha256(data).hexdigest()


def sha256_file(path):
    return sha256_bytes(path.read_bytes())


def parse_quaternion(text):
    match = re.search(
        r"\{x:\s*([^,]+),\s*y:\s*([^,]+),\s*z:\s*([^,]+),\s*w:\s*([^}]+)\}",
        text,
    )
    if not match:
        raise ValueError("could not parse serialized quaternion: " + text)
    return tuple(float(value) for value in match.groups())


def parse_profile(text):
    bones_section = text.split("  bones:\n", 1)[1].split("  bindings:\n", 1)[0]
    bones = []
    current = None
    for line in bones_section.splitlines():
        if line.startswith("  - path:"):
            if current is not None:
                bones.append(current)
            current = {"path": line.split(":", 1)[1].strip()}
        elif current is not None and line.startswith("    name:"):
            current["name"] = line.split(":", 1)[1].strip()
        elif current is not None and line.startswith("    openLocal:"):
            current["open"] = parse_quaternion(line)
        elif current is not None and line.startswith("    closedLocal:"):
            current["closed"] = parse_quaternion(line)
    if current is not None:
        bones.append(current)

    bindings_section = text.split("  bindings:\n", 1)[1].split("  openControls:", 1)[0]
    pattern = re.compile(
        r"  - control:\s*(\d+)\s*\n"
        r"    bonePath:\s*(.+)\s*\n"
        r"    centered:\s*(\d+)\s*\n"
        r"    influence:\s*([^\n]+)"
    )
    bindings = [
        {
            "control": int(control),
            "bonePath": path.strip(),
            "centered": bool(int(centered)),
            "influence": float(influence),
        }
        for control, path, centered, influence in pattern.findall(bindings_section)
    ]
    if not bones or not bindings:
        raise ValueError("profile YAML parser found no bones or bindings")
    for bone in bones:
        if not all(key in bone for key in ("name", "open", "closed")):
            raise ValueError("incomplete native bone record: " + str(bone))
    return bones, bindings


def quaternion_multiply(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (
        aw * bx + ax * bw + ay * bz - az * by,
        aw * by - ax * bz + ay * bw + az * bx,
        aw * bz + ax * by - ay * bx + az * bw,
        aw * bw - ax * bx - ay * by - az * bz,
    )


def native_delta_axis(open_q, closed_q):
    # Mirrors HandRigDriver: Quaternion.Inverse(openLocal) * closedLocal,
    # normalized and sign-canonicalized so the identity dot is non-negative.
    open_norm_squared = sum(component * component for component in open_q)
    inverse_open = tuple(
        value / open_norm_squared
        for value in (-open_q[0], -open_q[1], -open_q[2], open_q[3])
    )
    delta = quaternion_multiply(inverse_open, closed_q)
    length = math.sqrt(sum(component * component for component in delta))
    delta = tuple(component / length for component in delta)
    if delta[3] < 0.0:
        delta = tuple(-component for component in delta)
    w = max(-1.0, min(1.0, delta[3]))
    angle_rad = 2.0 * math.acos(w)
    sin_half = math.sqrt(max(0.0, 1.0 - w * w))
    if angle_rad < 1e-8 or sin_half < 1e-8:
        return (None, 0.0)
    axis = tuple(delta[index] / sin_half for index in range(3))
    axis_length = math.sqrt(sum(component * component for component in axis))
    axis = tuple(component / axis_length for component in axis)
    return (axis, math.degrees(angle_rad))


def native_flex_owner(name, delta_degrees):
    # Mirrors HandRigDriver.NativeFlexControlForName and its non-identity
    # fallback. The special negative owners are shared blend formulas.
    semantic = name.split(".R_", 1)[0].lower()
    if "hand.r.001" in semantic:
        owner = -2
    elif "thumb" in semantic:
        if "thumb_base" in semantic or semantic.endswith("_ctrl"):
            owner = 0
        elif "thumb_tip" in semantic or "_03" in semantic:
            owner = 2
        elif "_01" in semantic or "_02" in semantic:
            owner = 1
        else:
            owner = -1
    else:
        finger_index = next(
            (index for index, finger in enumerate(FINGERS) if finger in semantic), -1
        )
        if finger_index < 0:
            owner = -1
        else:
            first = (finger_index + 1) * 4
            if "_base" in semantic or semantic.endswith("_ctrl") or "_01" in semantic:
                owner = first
            elif "_02" in semantic:
                owner = first + 1
            elif "_03" in semantic or "_tip" in semantic:
                owner = first + 2
            else:
                owner = -1
    if owner == -1 and delta_degrees > 0.01:
        return "AVERAGE_ALL_CURL"
    if owner == -2:
        return "AVERAGE_NONTHUMB_CURL"
    return owner if owner >= 0 else "NONE"


def matches_segment(name, segment):
    prefix = segment + ".R_"
    if not name.lower().startswith(prefix.lower()) or len(name) <= len(prefix):
        return False
    suffix = name[len(prefix):]
    return suffix.isdigit()


def prefab_profile_guid(path):
    match = re.search(r"nativeProfile:.*guid:\s*([0-9a-f]+)", path.read_text())
    if not match:
        raise ValueError("nativeProfile reference not found in " + str(path))
    return match.group(1)


def normalized_binding_rows(rows):
    return sorted(
        (
            int(row["control"]),
            row["bonePath"],
            bool(row["centered"]),
            round(float(row["influence"]), 6),
        )
        for row in rows
    )


def find_exported_landmark(nodes_by_path, semantic):
    matches = []
    for node in nodes_by_path.values():
        name = node["BoneName"]
        if semantic.endswith(".R_end"):
            prefix = semantic + "_"
            matched = name.startswith(prefix) and name[len(prefix):].isdigit()
        else:
            prefix = semantic + ".R_"
            matched = name == semantic or (
                name.startswith(prefix) and name[len(prefix):].isdigit()
            )
        if matched:
            matches.append(node)
    if len(matches) != 1:
        raise ValueError(
            "expected one exported anatomy landmark " + semantic + "; found "
            + str(len(matches))
        )
    return matches[0]


def position_distance_metres(a, b):
    return math.sqrt(sum((float(a[i]) - float(b[i])) ** 2 for i in range(3)))


def load_actual_skeleton_audit(profile_bones):
    """Join the native profile to its exported prefab transforms and renderer weights."""
    export_manifest = json.loads(SKELETON_MANIFEST.read_text(encoding="utf-8"))
    if "1 unit = 1 metre" not in export_manifest.get("units", ""):
        raise ValueError("Elena skeleton export does not declare the metre convention")

    input_files = {
        "Elena_Left_Skeleton.json": SKELETON_EXPORT / "Elena_Left_Skeleton.json",
        "Elena_Right_Skeleton.json": SKELETON_EXPORT / "Elena_Right_Skeleton.json",
        "Elena_SkinningBindings.json": SKINNING_BINDINGS,
    }
    for name, path in input_files.items():
        expected = export_manifest.get("output_sha256", {}).get(name)
        if not expected or sha256_file(path) != expected:
            raise ValueError("Elena skeleton export hash mismatch for " + name)
    for asset in export_manifest.get("source_assets", []):
        if sha256_file(ROOT / asset["path"]) != asset["sha256"]:
            raise ValueError("Elena source asset hash mismatch for " + asset["path"])

    skinning = json.loads(SKINNING_BINDINGS.read_text(encoding="utf-8"))
    skinning_by_side = {hand["hand_side"]: hand for hand in skinning["hands"]}
    profile_paths = {bone["path"] for bone in profile_bones}
    sides = {}
    for side, _ in SIDES:
        skeleton = json.loads(
            (SKELETON_EXPORT / ("Elena_" + side + "_Skeleton.json")).read_text(
                encoding="utf-8"
            )
        )
        if skeleton.get("hand_side") != side:
            raise ValueError("Elena skeleton export side mismatch for " + side)
        nodes = skeleton.get("bones", [])
        nodes_by_path = {node["FullPath"]: node for node in nodes}
        if len(nodes_by_path) != len(nodes):
            raise ValueError("duplicate exported transform path for " + side)
        if not profile_paths.issubset(nodes_by_path):
            raise ValueError("native profile paths are missing from " + side + " hierarchy")

        hand = skinning_by_side.get(side)
        renderers = [] if hand is None else hand.get("renderers", [])
        if len(renderers) != 1:
            raise ValueError("expected one Elena skin renderer for " + side)
        renderer = renderers[0]
        renderer_bones = renderer.get("Bones", [])
        vertex_count = int(renderer.get("MeshVertexCount", -1))
        if len(renderer_bones) != int(renderer.get("BoneCount", -2)):
            raise ValueError("renderer bone count mismatch for " + side)
        if any(path not in nodes_by_path for path in renderer_bones):
            raise ValueError("renderer bone path is missing from " + side + " hierarchy")

        positive_weight_vertices = [0] * len(renderer_bones)
        influence_histogram = {}
        invalid_indices = 0
        invalid_weights = 0
        weight_sum_errors = 0
        vertex_indices = set()
        weight_rows = renderer.get("BoneWeights", [])
        for weight_row in weight_rows:
            vertex_index = int(weight_row["VertexIndex"])
            if vertex_index < 0 or vertex_index >= vertex_count or vertex_index in vertex_indices:
                raise ValueError("invalid or duplicate vertex weight index for " + side)
            vertex_indices.add(vertex_index)
            bone_indices = weight_row.get("BoneIndices", [])
            weights = weight_row.get("Weights", [])
            if len(bone_indices) != 4 or len(weights) != 4:
                raise ValueError("expected four legacy weight slots for " + side)
            active_bones = set()
            total = 0.0
            for bone_index, weight in zip(bone_indices, weights):
                bone_index = int(bone_index)
                weight = float(weight)
                if bone_index < 0 or bone_index >= len(renderer_bones):
                    invalid_indices += 1
                if not math.isfinite(weight) or weight < 0.0:
                    invalid_weights += 1
                    continue
                total += weight
                if weight > 0.0:
                    active_bones.add(bone_index)
            if abs(total - 1.0) > 1e-4:
                weight_sum_errors += 1
            influence_histogram[len(active_bones)] = (
                influence_histogram.get(len(active_bones), 0) + 1
            )
            for bone_index in active_bones:
                if 0 <= bone_index < len(positive_weight_vertices):
                    positive_weight_vertices[bone_index] += 1

        if len(weight_rows) != vertex_count or len(vertex_indices) != vertex_count:
            raise ValueError("vertex weight coverage mismatch for " + side)
        if invalid_indices or invalid_weights or weight_sum_errors:
            raise ValueError(
                "invalid skin weights for " + side + ": indices=" + str(invalid_indices)
                + ", values=" + str(invalid_weights) + ", sums=" + str(weight_sum_errors)
            )

        weight_count_by_path = {
            path: positive_weight_vertices[index]
            for index, path in enumerate(renderer_bones)
        }
        for profile_path in profile_paths:
            if profile_path not in weight_count_by_path:
                raise ValueError("profile bone is absent from renderer.bones[]: " + profile_path)
        sides[side] = {
            "skeleton": skeleton,
            "nodesByPath": nodes_by_path,
            "renderer": renderer,
            "rendererBones": renderer_bones,
            "positiveWeightVerticesByPath": weight_count_by_path,
            "influenceHistogram": influence_histogram,
            "rootScale": nodes[0].get("LocalScale", [None, None, None]),
            "meshAudit": {
                "rendererPath": renderer["RendererPath"],
                "meshAssetGuid": renderer["MeshAssetGuid"],
                "vertexCount": vertex_count,
                "rendererBoneCount": len(renderer_bones),
                "weightEntryCount": len(weight_rows),
                "bonesWithPositiveWeight": sum(value > 0 for value in positive_weight_vertices),
                "bonesWithoutPositiveWeight": sum(value == 0 for value in positive_weight_vertices),
                "invalidWeightIndices": invalid_indices,
                "invalidWeightValues": invalid_weights,
                "vertexWeightSumsOutside1e-4": weight_sum_errors,
                "positiveInfluenceHistogram": influence_histogram,
            },
        }

    left_renderer = sides["Left"]["renderer"]
    right_renderer = sides["Right"]["renderer"]
    same_renderer_bones = sides["Left"]["rendererBones"] == sides["Right"]["rendererBones"]
    same_weight_arrays = left_renderer["BoneWeights"] == right_renderer["BoneWeights"]
    same_mesh_asset = left_renderer["MeshAssetGuid"] == right_renderer["MeshAssetGuid"]
    if same_mesh_asset and (not same_renderer_bones or not same_weight_arrays):
        raise ValueError("shared Elena mesh has different bilateral bone or weight arrays")

    distances = {side: [] for side, _ in SIDES}
    distance_by_start_path = {side: {} for side, _ in SIDES}
    for side, _ in SIDES:
        nodes_by_path = sides[side]["nodesByPath"]
        for label, start_semantic, end_semantic in LANDMARK_SEGMENTS:
            start = find_exported_landmark(nodes_by_path, start_semantic)
            end = find_exported_landmark(nodes_by_path, end_semantic)
            metres = position_distance_metres(start["WorldPosition"], end["WorldPosition"])
            if not math.isfinite(metres) or metres <= 0.0:
                raise ValueError("invalid anatomical landmark distance " + label)
            distance = {
                "chain": label,
                "start": start_semantic,
                "end": end_semantic,
                "startPath": start["FullPath"],
                "metres": metres,
            }
            distances[side].append(distance)
            distance_by_start_path[side][start["FullPath"]] = distance

    differences = {}
    for left, right in zip(distances["Left"], distances["Right"], strict=True):
        key = (left["chain"], left["start"], left["end"])
        if key != (right["chain"], right["start"], right["end"]):
            raise ValueError("left/right landmark order mismatch")
        differences[key] = abs(left["metres"] - right["metres"])
    for side, _ in SIDES:
        for distance in distances[side]:
            key = (distance["chain"], distance["start"], distance["end"])
            distance["bilateralDifferenceMetres"] = differences[key]

    for side, _ in SIDES:
        sides[side]["landmarkDistances"] = distances[side]
        sides[side]["landmarkDistanceByStartPath"] = distance_by_start_path[side]
    audit = {
        "exportManifestSha256": sha256_file(SKELETON_MANIFEST),
        "leftSkeletonSha256": sha256_file(input_files["Elena_Left_Skeleton.json"]),
        "rightSkeletonSha256": sha256_file(input_files["Elena_Right_Skeleton.json"]),
        "skinningBindingsSha256": sha256_file(SKINNING_BINDINGS),
        "exportedSourceAssetHashesVerified": len(export_manifest.get("source_assets", [])),
        "coordinateAndUnitRule": export_manifest["coordinates"] + "; " + export_manifest["units"],
        "sameRendererBoneOrderLeftRight": same_renderer_bones,
        "sameMeshAssetLeftRight": same_mesh_asset,
        "sameWeightArraysLeftRight": same_weight_arrays,
        "sides": {
            side: {
                "hierarchyTransformCount": len(sides[side]["nodesByPath"]),
                "rootScale": sides[side]["rootScale"],
                **sides[side]["meshAudit"],
            }
            for side, _ in SIDES
        },
        "landmarkDistances": [
            {"side": side, **distance}
            for side, _ in SIDES
            for distance in sides[side]["landmarkDistances"]
        ],
        "bilateralLandmarkLengthDifferenceMaxMetres": max(differences.values()),
    }
    return sides, audit


def normalize_trace_driver_api_surface(text):
    """Ignore only the later access/null-guard edits; compare all runtime code exactly."""
    text = text.replace(
        "internal static float NativeFlexWeight(",
        "float NativeFlexWeight(",
    )
    text = text.replace(
        "internal static int NativeFlexControlForName(",
        "static int NativeFlexControlForName(",
    )
    text = text.replace(
        "            if (string.IsNullOrEmpty(name)) return -1;\n",
        "",
    )
    return text


def assert_trace_rig_inputs_stable(tested_code_sha):
    unchanged_paths = [
        str(path.relative_to(ROOT)).replace("\\", "/")
        for path in (PROFILE, LEFT_PREFAB, RIGHT_PREFAB)
    ]
    subprocess.run(
        ["git", "diff", "--exit-code", tested_code_sha, "HEAD", "--"]
        + unchanged_paths,
        cwd=ROOT,
        check=True,
    )
    driver_path = str(DRIVER.relative_to(ROOT)).replace("\\", "/")
    tested_driver = subprocess.run(
        ["git", "show", tested_code_sha + ":" + driver_path],
        cwd=ROOT,
        check=True,
        capture_output=True,
        text=True,
        encoding="utf-8",
    ).stdout
    if normalize_trace_driver_api_surface(DRIVER.read_text(encoding="utf-8")) != \
            normalize_trace_driver_api_surface(tested_driver):
        raise ValueError(
            "HandRigDriver runtime source differs from the trace-tested commit "
            "beyond the known API visibility and null-name guard edits"
        )


def main():
    profile_text = PROFILE.read_text(encoding="utf-8")
    driver_text = DRIVER.read_text(encoding="utf-8")
    bones, bindings = parse_profile(profile_text)
    trace_raw = gzip.decompress(TRACE_GZ.read_bytes())
    trace = json.loads(trace_raw)
    trace_run = json.loads(TRACE_RUN.read_text(encoding="utf-8"))
    trace_integrity = json.loads(TRACE_INTEGRITY.read_text(encoding="utf-8"))
    if trace.get("evidenceGrade") != "SOFTWARE_ELENA_SCENE":
        raise ValueError("unexpected trace grade")
    if trace.get("sceneName") != "AnatomicalHandLab":
        raise ValueError("unexpected trace scene")
    if sha256_file(TRACE_GZ) != trace_integrity.get("archiveSha256"):
        raise ValueError("compressed trace hash does not match its integrity record")
    if sha256_bytes(trace_raw) != trace_integrity.get("uncompressedJsonSha256"):
        raise ValueError("decompressed trace hash does not match its integrity record")
    if trace_run.get("testedCodeSha") != trace_integrity.get("testedCodeSha"):
        raise ValueError("PlayMode run and trace integrity code SHAs differ")
    if trace_run.get("result") != "Passed" or trace_run.get("exitCode") != 0:
        raise ValueError("source PlayMode evidence is not a passing run")

    profile_guid_left = prefab_profile_guid(LEFT_PREFAB)
    profile_guid_right = prefab_profile_guid(RIGHT_PREFAB)
    meta_guid_match = re.search(r"^guid:\s*([0-9a-f]+)", PROFILE_META.read_text(), re.MULTILINE)
    if not meta_guid_match:
        raise ValueError("profile asset GUID not found in its meta file")
    profile_asset_guid = meta_guid_match.group(1)
    if profile_guid_left != profile_guid_right or profile_guid_left != profile_asset_guid:
        raise ValueError("left/right prefabs do not reference the checked rig profile")

    required_driver_fragments = [
        "static int NativeFlexControlForName(string name)",
        "void ApplyNativeThumbOpposition(float[] v)",
        "void CacheNativeSpreadAxes()",
        "Quaternion.FromToRotation(thumbVector, indexVector)",
        "_nativeSpreadAxisLocal[index] =",
    ]
    missing_driver_fragments = [
        fragment for fragment in required_driver_fragments if fragment not in driver_text
    ]
    if missing_driver_fragments:
        raise ValueError("HandRigDriver mapping logic changed: " + str(missing_driver_fragments))
    if {binding["control"] for binding in bindings} != set(range(20)):
        raise ValueError("profile bindings do not cover all 20 controls")

    expected_binding_rows = normalized_binding_rows(bindings)
    expected_bone_paths = {bone["path"] for bone in bones}
    trace_checks = []
    for side in trace["sides"]:
        actual_bindings = normalized_binding_rows(side["controlBindings"])
        actual_paths = set(side["bonePaths"])
        if actual_bindings != expected_binding_rows:
            raise ValueError("trace/profile control bindings differ for " + side["side"])
        if actual_paths != expected_bone_paths:
            raise ValueError("trace/profile bone paths differ for " + side["side"])
        if side["boneCount"] != len(bones) or len(actual_bindings) != len(bindings):
            raise ValueError("trace side counts differ from the profile for " + side["side"])
        trace_checks.append(
            {
                "side": side["side"],
                "boneCount": side["boneCount"],
                "bindingCount": len(actual_bindings),
                "profileBindingsMatch": True,
                "profileBonePathsMatch": True,
            }
        )
    if {check["side"] for check in trace_checks} != {"Left", "Right"}:
        raise ValueError("trace does not contain both hands")

    actual_geometry, geometry_audit = load_actual_skeleton_audit(bones)

    assert_trace_rig_inputs_stable(trace_run["testedCodeSha"])

    bindings_by_path = {}
    for binding in bindings:
        bindings_by_path.setdefault(binding["bonePath"], []).append(binding)

    spread_control_by_path = {}
    for binding in bindings:
        control = binding["control"]
        if not binding["centered"] or control == 3 or control % 4 != 3:
            continue
        finger_index = control // 4 - 1
        if finger_index < 0 or finger_index >= len(FINGERS):
            continue
        segment = FINGERS[finger_index] + "_01"
        target = next((bone for bone in bones if matches_segment(bone["name"], segment)), None)
        if target is None:
            raise ValueError("spread MCP not found for control " + str(control))
        spread_control_by_path[target["path"]] = control

    thumb_base_paths = {
        bone["path"] for bone in bones if matches_segment(bone["name"], "thumb_base")
    }
    if len(thumb_base_paths) != 1:
        raise ValueError("expected one thumb_base pivot in native profile")

    output_path = OUT / "CONTROL_BONE_AXIS_MAPPING.csv"
    fieldnames = [
        "side",
        "sideRoot",
        "profileBoneIndex",
        "profileBoneName",
        "profileBonePath",
        "authoredBindingControls",
        "runtimeFlexOwner",
        "runtimeFlexSemantic",
        "nativeDeltaAxisFrame",
        "nativeDeltaAxisX",
        "nativeDeltaAxisY",
        "nativeDeltaAxisZ",
        "nativeOpenToClosedAngleDeg",
        "runtimeSpreadControl",
        "runtimeSpreadAxisRule",
        "runtimeOppositionControl",
        "runtimeOppositionAxisRule",
        "profileBindingCentered",
        "profileBindingInfluence",
        "actualTransformParentPath",
        "actualTransformParentName",
        "actualTransformParentDistanceMetres",
        "rendererBoneIndex",
        "positiveWeightVertexCount",
        "positiveWeightVertexFraction",
        "anatomicalChainName",
        "nextAnatomicalLandmark",
        "anatomicalLandmarkDistanceMetres",
        "bilateralAnatomicalLandmarkLengthDifferenceMetres",
    ]
    row_count = 0
    with output_path.open("w", newline="", encoding="utf-8") as output:
        writer = csv.DictWriter(output, fieldnames=fieldnames)
        writer.writeheader()
        for side, root_name in SIDES:
            for index, bone in enumerate(bones):
                axis, angle = native_delta_axis(bone["open"], bone["closed"])
                owner = native_flex_owner(bone["name"], angle)
                bone_bindings = bindings_by_path.get(bone["path"], [])
                spread_control = spread_control_by_path.get(bone["path"])
                opposition = 3 if bone["path"] in thumb_base_paths else ""
                side_geometry = actual_geometry[side]
                actual_node = side_geometry["nodesByPath"][bone["path"]]
                parent_path = actual_node.get("ParentPath") or ""
                parent_node = side_geometry["nodesByPath"].get(parent_path)
                parent_distance = (
                    ""
                    if parent_node is None
                    else f"{position_distance_metres(actual_node['WorldPosition'], parent_node['WorldPosition']):.9f}"
                )
                renderer_bone_index = side_geometry["rendererBones"].index(bone["path"])
                positive_weight_count = side_geometry["positiveWeightVerticesByPath"][bone["path"]]
                vertex_count = side_geometry["meshAudit"]["vertexCount"]
                landmark = side_geometry["landmarkDistanceByStartPath"].get(bone["path"])
                writer.writerow(
                    {
                        "side": side,
                        "sideRoot": root_name,
                        "profileBoneIndex": index,
                        "profileBoneName": bone["name"],
                        "profileBonePath": bone["path"],
                        "authoredBindingControls": ";".join(
                            str(binding["control"]) for binding in bone_bindings
                        ),
                        "runtimeFlexOwner": owner,
                        "runtimeFlexSemantic": (
                            CHANNELS[owner]
                            if isinstance(owner, int)
                            else owner
                        ),
                        "nativeDeltaAxisFrame": "bone-local open-to-closed quaternion delta",
                        "nativeDeltaAxisX": "" if axis is None else f"{axis[0]:.9f}",
                        "nativeDeltaAxisY": "" if axis is None else f"{axis[1]:.9f}",
                        "nativeDeltaAxisZ": "" if axis is None else f"{axis[2]:.9f}",
                        "nativeOpenToClosedAngleDeg": f"{angle:.6f}",
                        "runtimeSpreadControl": spread_control or "",
                        "runtimeSpreadAxisRule": (
                            "signed palm-normal from wrist/MCP/endpoint geometry; transformed into MCP local frame"
                            if spread_control is not None
                            else ""
                        ),
                        "runtimeOppositionControl": opposition,
                        "runtimeOppositionAxisRule": (
                            "dynamic Quaternion.FromToRotation(thumbTip-pivot,indexTip-pivot) in thumb-base parent frame"
                            if opposition
                            else ""
                        ),
                        "profileBindingCentered": ";".join(
                            "true" if binding["centered"] else "false"
                            for binding in bone_bindings
                        ),
                        "profileBindingInfluence": ";".join(
                            f"{binding['influence']:.6g}" for binding in bone_bindings
                        ),
                        "actualTransformParentPath": parent_path,
                        "actualTransformParentName": "" if parent_node is None else parent_node["BoneName"],
                        "actualTransformParentDistanceMetres": parent_distance,
                        "rendererBoneIndex": renderer_bone_index,
                        "positiveWeightVertexCount": positive_weight_count,
                        "positiveWeightVertexFraction": f"{positive_weight_count / vertex_count:.9f}",
                        "anatomicalChainName": "" if landmark is None else landmark["chain"],
                        "nextAnatomicalLandmark": "" if landmark is None else landmark["end"],
                        "anatomicalLandmarkDistanceMetres": (
                            "" if landmark is None else f"{landmark['metres']:.9f}"
                        ),
                        "bilateralAnatomicalLandmarkLengthDifferenceMetres": (
                            ""
                            if landmark is None
                            else f"{landmark['bilateralDifferenceMetres']:.9f}"
                        ),
                    }
                )
                row_count += 1

    subprocess.run(
        ["git", "merge-base", "--is-ancestor", MAPPING_SOURCE_COMMIT, "HEAD"],
        cwd=ROOT,
        check=True,
    )
    manifest = {
        "artifact": "bilateral-control-to-bone-axis-map",
        "mappingSourceCandidateCommit": MAPPING_SOURCE_COMMIT,
        "generatorSha256": sha256_file(Path(__file__).resolve()),
        "productionBaseline": "a0fb6473cadd44de2255b57c502783893540dea2",
        "profileAsset": str(PROFILE.relative_to(ROOT)).replace("\\", "/"),
        "profileAssetSha256": sha256_file(PROFILE),
        "profileAssetGuid": profile_asset_guid,
        "handRigDriver": str(DRIVER.relative_to(ROOT)).replace("\\", "/"),
        "handRigDriverSha256": sha256_file(DRIVER),
        "leftPrefabSha256": sha256_file(LEFT_PREFAB),
        "rightPrefabSha256": sha256_file(RIGHT_PREFAB),
        "sharedProfileGuid": profile_guid_left,
        "profileBindingInfluenceReferencedByDriver": "binding.influence" in driver_text,
        "driverMappingLogicSignaturesPresent": True,
        "traceFile": str(TRACE_GZ.relative_to(ROOT)).replace("\\", "/"),
        "traceGzipSha256": sha256_file(TRACE_GZ),
        "traceJsonSha256": sha256_bytes(trace_raw),
        "traceIntegrityRecordSha256": sha256_file(TRACE_INTEGRITY),
        "playModeRunRecordSha256": sha256_file(TRACE_RUN),
        "traceTestedCodeCommit": trace_run["testedCodeSha"],
        "tracePlayModeTestFilter": trace_run["filter"],
        "tracePlayModeTestResult": trace_run["result"],
        "tracePlayModeTestExitCode": trace_run["exitCode"],
        "traceUnityVersion": trace_run["unityVersion"],
        "traceFrameCount": trace_integrity["frameCount"],
        "traceTestedRigInputsMatchCurrentHead": True,
        "traceDriverEquivalenceRule": (
            "whole HandRigDriver source equality after normalizing only the "
            "NativeFlexWeight/NativeFlexControlForName visibility edits and "
            "the NativeFlexControlForName null-name guard; profile and prefab "
            "inputs require exact Git equality"
        ),
        "traceScene": trace["sceneName"],
        "traceCapturedUtc": trace["capturedUtc"],
        "traceMeasurementLayer": trace["measurementLayer"],
        "traceInterpretationLimit": trace["interpretationLimit"],
        "actualSkeletonGeometryAndSkinningAudit": geometry_audit,
        "profileBoneCount": len(bones),
        "profileBindingCount": len(bindings),
        "generatedCsvRows": row_count,
        "generatedCsvSha256": sha256_file(output_path),
        "traceSideChecks": trace_checks,
        "unityRunPerformedByThisGenerator": False,
    }
    (OUT / "audit-manifest.json").write_text(
        json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
    )
    print(
        json.dumps(
            {
                "profileBones": len(bones),
                "profileBindings": len(bindings),
                "csvRows": row_count,
                "traceChecks": trace_checks,
                "actualSkeletonSideChecks": {
                    side: {
                        "hierarchyTransformCount": geometry_audit["sides"][side]["hierarchyTransformCount"],
                        "rendererBoneCount": geometry_audit["sides"][side]["rendererBoneCount"],
                        "vertexCount": geometry_audit["sides"][side]["vertexCount"],
                        "bonesWithPositiveWeight": geometry_audit["sides"][side]["bonesWithPositiveWeight"],
                        "bonesWithoutPositiveWeight": geometry_audit["sides"][side]["bonesWithoutPositiveWeight"],
                    }
                    for side, _ in SIDES
                },
                "bilateralLandmarkLengthDifferenceMaxMetres": geometry_audit[
                    "bilateralLandmarkLengthDifferenceMaxMetres"
                ],
                "csvSha256": manifest["generatedCsvSha256"],
                "mappingSourceCommit": MAPPING_SOURCE_COMMIT,
            },
            ensure_ascii=False,
        )
    )


if __name__ == "__main__":
    main()
