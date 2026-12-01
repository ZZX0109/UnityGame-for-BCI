#!/usr/bin/env python3
"""Build K12 Markdown/JSON reports exclusively from Unity-generated evidence."""
import argparse
import csv
import json
import pathlib
import xml.etree.ElementTree as ET
from collections import defaultdict

ROOT = pathlib.Path(__file__).resolve().parents[1]
BASELINE = "34457cc26c26af2785824053ca2e6cb9390220d4"


def rows(name):
    with (ROOT / name).open(encoding="utf-8-sig", newline="") as handle:
        return list(csv.DictReader(handle))


def write(name, text):
    (ROOT / name).write_text(text.rstrip() + "\n", encoding="utf-8")


def number(value):
    return float(value or 0)


def fmt(value):
    return f"{number(value):.6f}"


def test_run(path):
    if not path or not path.exists():
        return {"status": "not-run", "xml": str(path) if path else ""}
    root = ET.parse(path).getroot()
    return {
        "status": "passed" if int(root.attrib.get("failed", "0")) == 0 else "failed",
        "xml": str(path.relative_to(ROOT)),
        "total": int(root.attrib.get("total", "0")),
        "passed": int(root.attrib.get("passed", "0")),
        "failed": int(root.attrib.get("failed", "0")),
        "skipped": int(root.attrib.get("skipped", "0")),
        "duration_seconds": float(root.attrib.get("duration", "0")),
        "failed_tests": [
            {
                "name": case.attrib.get("fullname", case.attrib.get("name", "")),
                "message": (case.findtext("failure/message") or "").strip(),
            }
            for case in root.iter("test-case") if case.attrib.get("result") == "Failed"
        ],
    }


def build(audit_xml, r11_xml):
    coverage_doc = json.loads((ROOT / "Coverage.json").read_text(encoding="utf-8"))
    coverage = coverage_doc["records"]
    matrix = rows("MatrixRecords.csv")
    negative = rows("NegativeControls.csv")
    opposition = rows("OppositionMeasurements.csv")
    spread = rows("SpreadMeasurements.csv")
    mirror = rows("MirrorMeasurements.csv")
    determinism = rows("Determinism.csv")

    mapping = [
        "# K12 Channel Mapping Report",
        "",
        "## Scope and evidence source",
        "",
        f"- Baseline: `{BASELINE}` (`Integrate typed bilateral replay with the authored Elena rigs`).",
        "- Real assets instantiated by Unity: `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab` and `ElenaHand_R.prefab`.",
        f"- Profile: `ElenaNativeRig_R.asset`; {coverage_doc['boneCountPerHand']} imported Transform bones per hand.",
        "- Driver: production `HandRigDriver.SetControls`; no test FK solver, no substitute skeleton and no `LastControls`-only assertions.",
        "- Neutral = `Profile.openControls`. Each channel uses Neutral plus Low=0, Mid=0.5 and High=1 while the other 19 stay neutral.",
        f"- Matrix rule: {coverage_doc['matrixRule']}.",
        "",
        "## Frozen measurement thresholds",
        "",
        f"- No-motion threshold: **{coverage_doc['zeroToleranceDegrees']} deg**, matching the existing R11 actual-rig Transform comparison and covering quaternion serialization/readback noise.",
        f"- Measurable-active threshold: **{coverage_doc['activeThresholdDegrees']} deg**, more than three times the no-motion threshold; it is not a requirement that unrelated joints be mathematically zero.",
        "- Endpoint no-motion threshold: **0.000001 m**. Mirror comparison allows 0.000002 m position error and 0.05 deg reflected-axis error.",
        "- Descendant world rotation caused by a parent is hierarchical motion, not local cross-talk. Ctrl/skin aliases and explicitly declared metacarpal/palm coupling are reported separately.",
        "",
        "## 20-channel actual readback",
        "",
        "| ID | Semantic | Neutral | Direct bindings | Left local readback | Right local readback | Left responding bones | Right responding bones |",
        "|---:|---|---:|---:|---:|---:|---:|---:|",
    ]
    for control in range(20):
        left = next(r for r in coverage if r["side"] == "left" and r["control"] == control)
        right = next(r for r in coverage if r["side"] == "right" and r["control"] == control)
        mapping.append(
            f"| {control} | {left['semantic']} | {left['neutralValue']} | {left['directBindingCount']} | "
            f"{left['directBindingsWithLocalReadback']}/{left['directBindingCount']} | "
            f"{right['directBindingsWithLocalReadback']}/{right['directBindingCount']} | "
            f"{left['respondingLocalBoneCount']} | {right['respondingLocalBoneCount']} |"
        )
    inactive = [f"{r['side']}:{r['semantic']}" for r in coverage if not r["active"]]
    mapping += [
        "",
        f"**Channels without measurable real-bone response:** {', '.join(inactive) if inactive else 'none'}.",
        "",
        "### Declared association categories",
        "",
        "- `direct-profile-binding`: path occurs in `ElenaNativeRigProfile.bindings` for this control.",
        "- `authored-ctrl-skin-alias`: open and closed local rotations match a directly bound bone; this identifies duplicated authored Ctrl/skin chains without assuming they are independent degrees of freedom.",
        "- `driver-declared-metacarpal-mcp-coupling`: native `_base` bones are assigned the same MCP control by `NativeFlexControlForName`.",
        "- `driver-declared-shared-palm-flexion`: `hand.R.001` follows the mean of the four MCP controls (`NativeFlexWeight(-2)`).",
        "- `hierarchical-world-motion-only`: the bone is a descendant of a bound bone; only its world pose is expected to follow.",
        "- Anything else above the no-motion threshold is listed as unlisted coupling, not silently accepted.",
        "",
        "## Left/right anatomical mapping",
        "",
        "The native path uses the same source-right bone-local open/closed rotations on both prefabs. The left prefab supplies the anatomical mirror through a negative root X scale. Validation compares complete bone axes and world positions under reflection across the YZ plane; it does not choose quaternion component signs to hide errors.",
        "",
        f"- Maximum corresponding local-rotation difference: **{max(number(r['left_right_local_rotation_difference_deg']) for r in mirror):.8f} deg**.",
        f"- Maximum reflected world-position error: **{max(number(r['reflected_world_position_error_m']) for r in mirror):.10f} m**.",
        f"- Maximum reflected bone-axis error: **{max(number(r['reflected_world_axis_error_deg']) for r in mirror):.8f} deg**.",
        "",
        "Detailed per-bone evidence: `MirrorMeasurements.csv` and `BilateralInfluenceComparison.csv`.",
        "",
        "## Traceability files",
        "",
        "`ChannelPerturbations.csv` contains every Neutral-relative Low/Mid/High bone readback. `LeftHandInfluenceMatrix.csv`, `RightHandInfluenceMatrix.csv` and `ControlInfluenceMatrix.csv` contain the local-rotation matrices; separate world matrices are also supplied.",
    ]
    write("ChannelMappingReport.md", "\n".join(mapping))

    cross = [
        "# K12 Cross-Talk Report",
        "",
        "## Decision rule",
        "",
        "A multi-bone response is not automatically a failure. The audit separates direct bindings, authored aliases, metacarpal/MCP coupling, shared palm closure and parent-to-child world motion from non-target-finger local motion.",
        "",
        "| Side | ID | Semantic | Maximum non-target-finger local delta (deg) | Unlisted local couplings |",
        "|---|---:|---|---:|---|",
    ]
    for r in coverage:
        cross.append(f"| {r['side']} | {r['control']} | {r['semantic']} | {r['nonTargetFingerMaxLocalDegrees']:.8f} | {r['unlistedLocalCouplings'] or 'none'} |")
    unlisted = [r for r in coverage if r["unlistedLocalCouplings"]]
    cross += ["", "## Unlisted coupling conclusion", ""]
    if unlisted:
        for r in unlisted:
            cross.append(f"- **{r['side']} {r['semantic']}**: {r['unlistedLocalCouplings']}.")
    else:
        cross.append(f"No local rotation above {coverage_doc['zeroToleranceDegrees']} deg fell outside the declared association categories.")
    cross += [
        "",
        "The shared palm and metacarpal responses remain visible in `MatrixRecords.csv` even when classified as declared. Their presence is not removed from the matrix.",
        "",
        "## Spread independence",
        "",
        "| Side | Channel | Low MCP deg | High MCP deg | Low endpoint m | High endpoint m | Low away-dot m | High away-dot m |",
        "|---|---|---:|---:|---:|---:|---:|---:|",
    ]
    for r in spread:
        cross.append(f"| {r['side']} | {r['control_semantic']} | {fmt(r['low_mcp_delta_deg'])} | {fmt(r['high_mcp_delta_deg'])} | {fmt(r['low_endpoint_delta_m'])} | {fmt(r['high_endpoint_delta_m'])} | {fmt(r['low_away_dot_m'])} | {fmt(r['high_away_dot_m'])} |")
    cross += [
        "",
        "Positive high away-dot and negative low away-dot mean the endpoint moves away from/toward the mean of the other three fingertips in hand-root coordinates. PIP/DIP local rotations and non-target fingers are separately gated by the Unity test.",
        "",
        "## Thumb opposition",
        "",
        "| Side | Neutral tip distance m | Low m | High m | Neutral separation deg | Low deg | High deg |",
        "|---|---:|---:|---:|---:|---:|---:|",
    ]
    for r in opposition:
        cross.append(f"| {r['side']} | {fmt(r['neutral_tip_distance_m'])} | {fmt(r['low_tip_distance_m'])} | {fmt(r['high_tip_distance_m'])} | {fmt(r['neutral_tip_separation_deg'])} | {fmt(r['low_tip_separation_deg'])} | {fmt(r['high_tip_separation_deg'])} |")
    cross += ["", "Opposition is evaluated by actual thumb/index endpoint geometry, not by a thumb quaternion alone."]
    write("CrossTalkReport.md", "\n".join(cross))

    neg = [
        "# K12 Negative Control Report",
        "",
        "These checks prove that the audit can reject incorrect mappings and invalid production input. N5 deliberately swaps `index_02` and `middle_02` paths in a cloned in-memory profile assigned to a real Elena instance; production assets and runtime scripts are not modified.",
        "",
        "| ID | Result | Acceptance rule | Actual Transform evidence |",
        "|---|---|---|---|",
    ]
    for r in negative:
        neg.append(f"| {r['negative_control_id']} | {'PASS' if r['passed'] == 'True' else 'FAIL'} | {r['acceptance_rule']} | `{r['actual_transform_evidence']}` |")
    neg += [
        "",
        "N1/N2 isolate PIP from adjacent joints and fingers. N3 measures thumb/index endpoints. N4 checks spread isolation. N5 requires the influence signature to change after deliberate corruption. N6 distinguishes local PIP response from parent-driven world motion. N7 uses different left/right inputs. N8 checks NaN, Infinity, below-range, above-range and wrong-length arrays.",
    ]
    write("NegativeControlReport.md", "\n".join(neg))

    consumers = defaultdict(list)
    for r in matrix:
        if number(r["max_local_rotation_delta_deg"]) > coverage_doc["zeroToleranceDegrees"]:
            consumers[(r["side"], r["bone_path"], r["imported_bone_name"])].append(r)
    redundant = [
        "# K12 Redundancy Audit",
        "",
        "A bone with multiple control consumers is listed explicitly. Shared bones can be valid multi-axis anatomy; duplicated Ctrl/skin chains are redundancy in representation, not extra anatomical degrees of freedom.",
        "",
        "| Side | Bone | Consumer controls | Association categories |",
        "|---|---|---|---|",
    ]
    multi_count = 0
    for (side, path, name), entries in sorted(consumers.items()):
        controls = sorted({int(r["control_id"]) for r in entries})
        if len(controls) < 2:
            continue
        multi_count += 1
        categories = sorted({r["association"] for r in entries})
        redundant.append(f"| {side} | `{name}` | {', '.join(f'{c}:{next(r['control_semantic'] for r in entries if int(r['control_id']) == c)}' for c in controls)} | {', '.join(categories)} |")
    redundant += [
        "",
        f"**Bones with more than one control consumer:** {multi_count} per both-side table (side-separated count).",
        "",
        "Expected multi-axis consumers include thumb CMC/opposition on `thumb_base`, MCP flexion/spread on each `_01`, and four MCP controls on shared palm closure. Any consumer outside the categories documented in `ChannelMappingReport.md` is also surfaced as unlisted coupling.",
        "",
        "Zero-response channels, if any, are identified in `Coverage.json`; none are hidden by removing zero columns from the CSV matrices.",
    ]
    write("RedundancyAudit.md", "\n".join(redundant))

    audit = test_run(audit_xml)
    regression = test_run(r11_xml)
    summary = {
        "baseline_commit": BASELINE,
        "scope": "K12 20-channel real-Elena independence audit",
        "production_files_modified": False,
        "unity_version": "2022.3.62f3c1",
        "real_assets": [coverage_doc["assetLeft"], coverage_doc["assetRight"]],
        "bones_per_hand": coverage_doc["boneCountPerHand"],
        "channels_per_hand": 20,
        "levels_per_channel": ["Neutral", "Low=0", "Mid=0.5", "High=1"],
        "channel_runs_including_neutral": sum(r["runsIncludingNeutral"] for r in coverage),
        "active_channels": {
            "left": sum(1 for r in coverage if r["side"] == "left" and r["active"]),
            "right": sum(1 for r in coverage if r["side"] == "right" and r["active"]),
        },
        "direct_binding_readback_complete": all(r["directBindingCount"] == r["directBindingsWithLocalReadback"] for r in coverage),
        "unlisted_crosstalk": [
            {"side": r["side"], "control": r["control"], "semantic": r["semantic"], "bones": r["unlistedLocalCouplings"].split("|")}
            for r in coverage if r["unlistedLocalCouplings"]
        ],
        "negative_controls": {
            "total": len(negative),
            "passed": sum(r["passed"] == "True" for r in negative),
            "failed": [r["negative_control_id"] for r in negative if r["passed"] != "True"],
        },
        "determinism": {
            "max_local_difference_deg": max(number(r["max_local_difference_deg"]) for r in determinism),
            "max_world_difference_deg": max(number(r["max_world_difference_deg"]) for r in determinism),
            "max_world_position_difference_m": max(number(r["max_world_position_difference_m"]) for r in determinism),
        },
        "control_audit_test_run": audit,
        "r11_regression_test_run": regression,
        "claims_excluded": ["optical tracking", "physical-device recognition", "clinical validation"],
        "formal_acceptance_note": "Only actual Transform measurements and executed Unity tests are eligible. Reports do not convert pre-existing production defects into passes.",
    }
    (ROOT / "TestSummary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--audit-xml", type=pathlib.Path)
    parser.add_argument("--r11-xml", type=pathlib.Path)
    args = parser.parse_args()
    build(args.audit_xml, args.r11_xml)
