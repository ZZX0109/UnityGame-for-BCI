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

    tested_inputs = [
        str(path.relative_to(ROOT)).replace("\\", "/")
        for path in (DRIVER, PROFILE, LEFT_PREFAB, RIGHT_PREFAB)
    ]
    subprocess.run(
        ["git", "diff", "--exit-code", trace_run["testedCodeSha"], "HEAD", "--"]
        + tested_inputs,
        cwd=ROOT,
        check=True,
    )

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
        "traceScene": trace["sceneName"],
        "traceCapturedUtc": trace["capturedUtc"],
        "traceMeasurementLayer": trace["measurementLayer"],
        "traceInterpretationLimit": trace["interpretationLimit"],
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
                "csvSha256": manifest["generatedCsvSha256"],
                "mappingSourceCommit": MAPPING_SOURCE_COMMIT,
            },
            ensure_ascii=False,
        )
    )


if __name__ == "__main__":
    main()
