#!/usr/bin/env python3
"""Audit the serialized Elena native-pose control bindings and rotation deltas.

The output mirrors the formulas in HandRigDriver.BindNative/ApplyNative. It is
profile/source analysis only; it does not measure runtime transforms or motion.
Uses only Python's standard library.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import re
from pathlib import Path
from typing import Any


NUMBER = r"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?"
QUATERNION_RE = re.compile(
    rf"\{{\s*x:\s*({NUMBER})\s*,\s*y:\s*({NUMBER})\s*,\s*z:\s*({NUMBER})\s*,\s*w:\s*({NUMBER})\s*\}}"
)


def parse_local_rotation(block: str, field: str) -> tuple[float, float, float, float]:
    match = re.search(rf"^\s*{re.escape(field)}:\s*(\{{[^\n]+\}})", block, re.MULTILINE)
    if not match:
        raise ValueError(f"missing {field} in native bone block")
    values = QUATERNION_RE.fullmatch(match.group(1))
    if not values:
        raise ValueError(f"invalid {field} quaternion: {match.group(1)}")
    return tuple(float(value) for value in values.groups())  # type: ignore[return-value]


def parse_native_bones(text: str) -> dict[str, dict[str, Any]]:
    section = text.split("  bones:\n", 1)[1].split("  bindings:\n", 1)[0]
    starts = list(re.finditer(r"^  - path: (.+)$", section, re.MULTILINE))
    bones: dict[str, dict[str, Any]] = {}
    for index, start in enumerate(starts):
        end = starts[index + 1].start() if index + 1 < len(starts) else len(section)
        block = section[start.start():end]
        path = start.group(1).strip()
        name_match = re.search(r"^    name: (.+)$", block, re.MULTILINE)
        if not name_match:
            raise ValueError(f"missing name for bone path {path}")
        bones[path] = {
            "name": name_match.group(1).strip(),
            "open": parse_local_rotation(block, "openLocal"),
            "closed": parse_local_rotation(block, "closedLocal"),
        }
    return bones


def parse_bindings(text: str) -> list[dict[str, Any]]:
    section = text.split("  bindings:\n", 1)[1].split("  openControls:", 1)[0]
    starts = list(re.finditer(r"^  - control: (\d+)$", section, re.MULTILINE))
    result = []
    for index, start in enumerate(starts):
        end = starts[index + 1].start() if index + 1 < len(starts) else len(section)
        block = section[start.start():end]
        path_match = re.search(r"^    bonePath: (.+)$", block, re.MULTILINE)
        centered_match = re.search(r"^    centered: (\d+)$", block, re.MULTILINE)
        influence_match = re.search(rf"^    influence: ({NUMBER})$", block, re.MULTILINE)
        if not path_match or not centered_match or not influence_match:
            raise ValueError(f"incomplete binding block for control {start.group(1)}")
        result.append({
            "control": int(start.group(1)),
            "bone_path": path_match.group(1).strip(),
            "centered": bool(int(centered_match.group(1))),
            "influence": float(influence_match.group(1)),
        })
    return result


def multiply(a: tuple[float, ...], b: tuple[float, ...]) -> tuple[float, float, float, float]:
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (
        aw * bx + ax * bw + ay * bz - az * by,
        aw * by - ax * bz + ay * bw + az * bx,
        aw * bz + ax * by - ay * bx + az * bw,
        aw * bw - ax * bx - ay * by - az * bz,
    )


def inverse(q: tuple[float, ...]) -> tuple[float, float, float, float]:
    x, y, z, w = q
    norm2 = x * x + y * y + z * z + w * w
    if norm2 <= 1e-16:
        raise ValueError("zero-norm quaternion in native profile")
    return (-x / norm2, -y / norm2, -z / norm2, w / norm2)


def normalize(q: tuple[float, ...]) -> tuple[float, float, float, float]:
    norm = math.sqrt(sum(value * value for value in q))
    if norm <= 1e-12:
        raise ValueError("zero-norm quaternion delta")
    return tuple(value / norm for value in q)  # type: ignore[return-value]


def delta_axis_angle(open_q: tuple[float, ...], closed_q: tuple[float, ...]) -> dict[str, Any]:
    # Matches Quaternion.Inverse(openLocal) * closedLocal and the runtime's
    # shortest-hemisphere selection against Quaternion.identity.
    delta = normalize(multiply(inverse(open_q), closed_q))
    if delta[3] < 0:
        delta = tuple(-value for value in delta)  # type: ignore[assignment]
    vector_length = math.sqrt(sum(value * value for value in delta[:3]))
    angle = math.degrees(2 * math.atan2(vector_length, max(-1.0, min(1.0, delta[3]))))
    if vector_length <= 1e-9:
        axis = None
    else:
        axis = [round(value / vector_length, 8) for value in delta[:3]]
    return {
        "delta_quaternion_xyzw": [round(value, 8) for value in delta],
        "axis_in_runtime_delta_basis": axis,
        "angle_degrees": round(angle, 6),
    }


def flex_control_for_name(name: str) -> int:
    marker = name.find(".R_")
    if marker >= 0:
        name = name[:marker]
    if "hand.R.001" in name:
        return -2
    if "thumb" in name:
        if "thumb_base" in name or name.lower().endswith("_ctrl"):
            return 0
        if "thumb_tip" in name or "_03" in name:
            return 2
        if "_01" in name or "_02" in name:
            return 1
        return -1
    for finger, word in enumerate(("index", "middle", "ring", "pinky")):
        if word in name:
            first = (finger + 1) * 4
            if "_base" in name or name.lower().endswith("_ctrl") or "_01" in name:
                return first
            if "_02" in name:
                return first + 1
            if "_03" in name or "_tip" in name:
                return first + 2
            return -1
    return -1


def operation_for(binding: dict[str, Any], bone_name: str) -> str:
    control = binding["control"]
    if binding["centered"] and "thumb_base" in bone_name:
        return "thumb_opposition_endpoint_alignment"
    if binding["centered"] and control % 4 == 3:
        return "spread_about_open_pose_axis"
    return "native_flexion_pose_delta"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("native_profile", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    raw = args.native_profile.read_bytes()
    text = raw.decode("utf-8-sig").replace("\r\n", "\n").replace("\r", "\n")
    bones = parse_native_bones(text)
    bindings = parse_bindings(text)

    enriched = []
    for binding in bindings:
        bone = bones.get(binding["bone_path"])
        if bone is None:
            raise ValueError(f"binding path is absent from native bones: {binding['bone_path']}")
        operation = operation_for(binding, bone["name"])
        flex_control = flex_control_for_name(bone["name"])
        row = {
            **binding,
            "bone_name": bone["name"],
            "operation": operation,
            "name_based_flex_control": flex_control,
            "profile_delta_matches_binding_control": (
                operation == "native_flexion_pose_delta" and flex_control == binding["control"]
            ),
        }
        if operation == "native_flexion_pose_delta":
            row["delta"] = delta_axis_angle(bone["open"], bone["closed"])
        elif operation == "spread_about_open_pose_axis":
            row["axis_source"] = "HandRigDriver.CacheNativeSpreadAxes from open-pose wrist/MCP/end transforms"
        else:
            row["axis_source"] = "HandRigDriver.ApplyNativeThumbOpposition from current thumb/index endpoints"
        enriched.append(row)

    enriched.sort(key=lambda row: (row["control"], row["bone_name"], row["bone_path"]))
    result = {
        "schema": "neuralife.elena-native-pose-channel-audit/1.0.0",
        "source_profile": args.native_profile.name,
        "source_profile_sha256": hashlib.sha256(raw).hexdigest(),
        "profile_bone_count": len(bones),
        "binding_count": len(enriched),
        "unique_control_count": len({row["control"] for row in enriched}),
        "runtime_formula": "BindNative: delta = normalize(Inverse(openLocal) * closedLocal); ApplyNative: openLocal * Slerp(identity, delta, weight), then separate spread and thumb opposition operations.",
        "bindings": enriched,
        "measurement_scope": "Serialized pose/profile plus source-code formula audit only; no Unity runtime transform, vertex response, left-hand axis, or clinical ROM measurement.",
    }
    rendered = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(rendered, encoding="utf-8")
    print(rendered, end="")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
