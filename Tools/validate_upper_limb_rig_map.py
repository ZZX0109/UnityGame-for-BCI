"""Validate the current bilateral BindPose-aware upper-limb rig map."""

from __future__ import annotations

import argparse
import hashlib
import json
import math
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
DEFAULT_MAP = ROOT / "evidence" / "R51" / "upper-limb-rig-map.json"
DEFAULT_EXPORT_LOG = ROOT / "evidence" / "R51" / "rig-map-export.log"


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def finite_vector(value: dict[str, float], keys: tuple[str, ...]) -> bool:
    return all(math.isfinite(float(value[key])) for key in keys)


def valid_quaternion(value: dict[str, float]) -> bool:
    if not finite_vector(value, ("x", "y", "z", "w")):
        return False
    norm = math.sqrt(sum(float(value[key]) ** 2 for key in ("x", "y", "z", "w")))
    return norm > 1e-6


def validate(map_path: Path, export_log_path: Path) -> dict[str, object]:
    raw = map_path.read_bytes()
    export_log = export_log_path.read_bytes()
    log_text = export_log.decode("utf-8", errors="replace")
    require(log_text.startswith(
        "# Sanitized Unity Editor batch log; dynamic player-connection endpoint lines omitted.\n"),
        "Unity export log is not the sanitized review copy")
    require("Exported BindPose-aware rig map:" in log_text,
            "Unity export log does not contain the rig-map export marker")
    require("Exiting batchmode successfully now!" in log_text,
            "Unity batch export did not finish successfully")
    rig_map = json.loads(raw)
    map_schema = rig_map.get("schemaVersion")
    require(map_schema in (
        "neuralife.upper-limb-rig-map/2.0.0",
        "neuralife.upper-limb-rig-map/3.0.0"),
            "Unexpected rig-map schema")
    has_clavicle_articulation = map_schema == "neuralife.upper-limb-rig-map/3.0.0"
    require("PoseNaturalSeated" in rig_map.get("poseCapture", ""),
            "Runtime geometry capture pose is not identified")
    require(rig_map.get("skeletonWriter") == "FullBodyPoseController",
            "The unique skeleton writer is not identified")
    require(rig_map.get("hasIndependentClavicleOrScapulaBones") is True,
            "Expected the source asset's independent clavicle bones")
    require(rig_map.get("clavicleBonePaths") and len(rig_map.get("scapulaBonePaths", [])) == 0,
            "Expected clavicles and no scapula bones in the current asset")
    require(len(rig_map.get("arms", [])) == 2, "Expected exactly two arm maps")

    side_results = []
    for side in rig_map["arms"]:
        side_name = side.get("side")
        require(side_name in ("Left", "Right"), f"Invalid side: {side_name}")
        bones = side.get("bones", [])
        require(bones, f"No bone mappings for {side_name}")
        by_role: dict[str, list[dict[str, object]]] = {}
        for bone in bones:
            by_role.setdefault(str(bone.get("role")), []).append(bone)
            require(bool(bone.get("pathFromAvatarRoot")),
                    f"Missing transform path for {side_name} {bone.get('name')}")
            require(valid_quaternion(bone.get("localRestRotation", {}))
                    if bone.get("localRestPoseCaptured") else True,
                    f"Invalid bind-pose rotation for {side_name} {bone.get('name')}")

        for role in ("clavicle", "upper_arm", "elbow_forearm", "wrist"):
            matches = by_role.get(role, [])
            require(len(matches) == 1, f"Expected one {role} map for {side_name}")
            bone = matches[0]
            require(bone.get("bindPoseCaptured") is True
                    and bone.get("bindPoseMappingsConsistent") is True
                    and bone.get("localRestPoseCaptured") is True,
                    f"Incomplete or inconsistent BindPose mapping for {side_name} {role}")
            matrix = bone.get("bindPoseWorldMatrixRowMajor", [])
            require(len(matrix) == 16 and all(math.isfinite(float(v)) for v in matrix),
                    f"Invalid bind-pose world matrix for {side_name} {role}")

        controls = by_role.get("hand_control_root", [])
        require(len(controls) == 1, f"Expected one hand control root for {side_name}")
        require(controls[0].get("isSkinnedBone") is False
                and controls[0].get("localRestPoseCaptured") is True,
                f"Hand control root is not distinguished from the skin skeleton for {side_name}")

        hand_bones = by_role.get("hand_skeleton_bone", [])
        require(len(hand_bones) >= 10, f"Hand skeleton is incomplete for {side_name}")
        for bone in hand_bones:
            require(bone.get("isSkinnedBone") is True
                    and bone.get("bindPoseCaptured") is True
                    and bone.get("bindPoseMappingsConsistent") is True
                    and bone.get("localRestPoseCaptured") is True,
                    f"Incomplete hand-skeleton BindPose for {side_name} {bone.get('name')}")
            require(len(bone.get("bindPoseWorldMatrixRowMajor", [])) == 16,
                    f"Missing bind-pose matrix for {side_name} {bone.get('name')}")

        if has_clavicle_articulation:
            require(side.get("supportsClavicleArticulation") is True,
                    f"Bound clavicle articulation is missing for {side_name}")
            require(finite_vector(side.get("claviclePivotPositionBodyM", {}), ("x", "y", "z"))
                    and valid_quaternion(side.get("neutralClavicleRotationBody", {})),
                    f"Invalid clavicle pivot or neutral rotation for {side_name}")
            for axis_key in ("clavicleProtractionAxisBody", "clavicleElevationAxisBody",
                             "clavicleAxialRotationAxisBody"):
                axis = side.get(axis_key, {})
                require(finite_vector(axis, ("x", "y", "z"))
                        and sum(float(axis[key]) ** 2 for key in ("x", "y", "z")) > 1e-6,
                        f"Invalid {axis_key} for {side_name}")
        else:
            require(side.get("clavicleOrScapulaArticulation") is False,
                    f"Clavicle articulation is incorrectly claimed for {side_name}")
        side_results.append({
            "side": side_name,
            "clavicle_bind_pose_mapped": True,
            "upper_arm_forearm_wrist_bind_pose_mapped": True,
            "hand_control_root_is_non_skinned": True,
            "hand_skinned_bones": len(hand_bones),
            "hand_bind_poses_consistent": True,
            "shoulder_girdle_articulation_claimed": has_clavicle_articulation,
        })

    return {
        "schemaVersion": "neuralife.upper-limb-rig-map-validation/2.0.0",
        "rigMap": str(map_path.relative_to(ROOT)).replace("\\", "/"),
        "rigMapSha256": hashlib.sha256(raw).hexdigest(),
        "unityExportLog": str(export_log_path.relative_to(ROOT)).replace("\\", "/"),
        "unityExportLogSha256": hashlib.sha256(export_log).hexdigest(),
        "unityBatchExport": "PASS",
        "result": "PASS",
        "sourceAsset": rig_map["prefabAssetPath"],
        "rigMapSchemaVersion": map_schema,
        "scapulaBoneCount": len(rig_map.get("scapulaBonePaths", [])),
        "clavicleArticulationStatus": rig_map.get("clavicleArticulationStatus", ""),
        "sides": side_results,
        "limitations": ([
            "The three clavicle channels are software simulation controls with engineering ROM ranges, not clinical measurements.",
            "No scapula bones or scapula articulation are present in this asset map.",
            "The map is an asset and software audit, not clinical or human measurement evidence.",
        ] if has_clavicle_articulation else [
            "Clavicle bones are mapped but not actuated by the historical 7-DOF controller.",
            "No scapula bones or scapula articulation are present in this asset map.",
            "The map is an asset and software audit, not clinical or human measurement evidence.",
        ]),
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--map", type=Path, default=DEFAULT_MAP, help="Rig-map JSON to validate")
    parser.add_argument("--export-log", type=Path, default=DEFAULT_EXPORT_LOG,
                        help="Unity batch export log to validate")
    parser.add_argument("--output", type=Path, help="Write validation evidence JSON")
    args = parser.parse_args()
    result = validate(args.map.resolve(), args.export_log.resolve())
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
