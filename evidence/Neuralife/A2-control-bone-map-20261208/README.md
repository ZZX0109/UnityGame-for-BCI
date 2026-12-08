# Bilateral Elena FF control-to-bone and axis map

This is a source-derived mapping artifact for the 20 visual control channels and the actual Elena transforms recorded by the existing software-scene trace. It advances A2/A4 mapping evidence; it does **not** complete either stage.

## Exact inputs

| Identity | SHA / value | Purpose |
| --- | --- | --- |
| Production baseline | `a0fb6473cadd44de2255b57c502783893540dea2` | Fixed R20 line |
| Candidate code used as the mapping source | `34da1ca85d51a718e18f111e78d2e8012b9ecfc0` | Exact source commit pinned by the generator |
| Source scene trace tested commit | `0ba23ed6ffe0951f257b532fb212825a5eb2e35b` | Existing A6 PlayMode capture |
| Native rig profile asset | `ElenaNativeRig_R.asset`, SHA-256 `b4613801530dffa5517289bd058e979f6b8ef5109b26bda4bb15ff3af9606ef9` | 69 bone records and 21 authored bindings |
| `HandRigDriver.cs` | SHA-256 `a0669aaaaf37c4711e693f0d6ed29b07ef5556a8cead10ea80b2c0e1af2c5059` | Runtime flex ownership and dynamic spread/opposition rules |
| Left prefab | SHA-256 `5fc52c133b72ec7695ef59c9d4166f39d152a9cf84b0a6615eb94aaa172351e6` | References shared profile GUID `4bb3abbb17fc02447b5fbfb277dc3ce0` |
| Right prefab | SHA-256 `7f68d05e21cc7328574f220de51426c69f6e9be1340da19d6758cceaf36f7dbb` | References the same profile GUID |
| Existing bilateral scene trace | Gzip SHA-256 `af497e3970eea22e43a604f32960c529ab2d861179205b227b90eb2c816bb2f1`; uncompressed SHA-256 `297622f3cac351962d1a7c3e8c16608e464802a922f2c0891cedc6843eceec80` | Side-specific runtime bone paths and bindings |

The profile asset and both prefabs are byte-for-byte unchanged from the existing PlayMode trace commit. `HandRigDriver.cs` has only the later `NativeFlexWeight` / `NativeFlexControlForName` visibility changes and the `NativeFlexControlForName` null-name guard; the generator normalizes those three API-surface edits, then compares the entire remaining driver source to the trace-tested commit. Both prefabs currently point to the only checked-in native profile (`ElenaNativeRig_R.asset`); there is no separate `ElenaNativeRig_L.asset` in this branch. In the CSV, `sideRoot` names the trace side record, not a Unity GameObject name; `profileBonePath` is relative to that side's bound rig root.

## Mapping result

`CONTROL_BONE_AXIS_MAPPING.csv` has one row for each of the 69 native profile bones on each side (138 rows); its SHA-256 is `f7e61547856e3a9d87eb9adb8bb79d9c9845f1d2c2f8261718ae2980492f9c6a`. The generator confirms that the existing trace has 69 paths and 21 binding rows per side, and that both sides' path and binding records exactly match the profile. The 21 bindings cover all 20 control indices; channel 1 has two authored bone bindings. [`audit-manifest.json`](audit-manifest.json) records the source and output hashes.

## Actual transform, landmark, and skin-weight audit

The same CSV now carries each native profile bone's parent-transform distance and its `SkinnedMeshRenderer.bones[]` index, plus the number/fraction of vertices with a positive weight for that renderer bone. It also records 20 named landmark-to-landmark distances per side: thumb base through distal endpoint, and each finger base through distal endpoint. Distances come from the checked-in Unity skeleton export's `WorldPosition` values. The export manifest states that one Unity unit is one metre and records the Unity coordinate convention; these are prefab geometry measurements, not human anthropometry or measured ROM.

The export hash checks passed for the two 84-transform hierarchies, skinning inventory, and four source assets. Each side has one renderer with 16,330 vertices and 69 renderer bones. All 16,330 vertices have four legacy weight slots; every index is in the renderer's `bones[]` range, all weights are finite and nonnegative, and every vertex sum is within `1e-4` of 1. The active slot histogram is 5,473 vertices with one positive influence, 4,781 with two, 3,885 with three, and 2,191 with four. Twenty-two renderer bones have at least one positive-weight vertex; 47 have none. A zero-weight helper/end bone is reported as such, not classified as a skinning defect by count alone.

The left and right prefabs reference the same mesh asset and have identical renderer bone order and weight arrays. All 20 measured landmark distances match across the mirrored prefab pair; maximum bilateral difference is 0 metres. The left root has the authored negative X scale while the right root has the corresponding positive X scale. These values establish the current asset geometry and weight distribution; they do not prove how the runtime driver deforms the mesh or whether the shared profile is anatomically sufficient.

| Channel | Visual control | Primary authored bone path(s) | Additional runtime motion |
| ---: | --- | --- | --- |
| 0 | Thumb CMC/base flexion | `thumb_base.R_03` | Native helper bones can share this named flex mapping |
| 1 | Thumb MCP flexion | `thumb_01.R_08`, `thumb_02.R_09` | Both bones use the same channel; they are not independent |
| 2 | Thumb IP flexion | `thumb_03.R_010` | — |
| 3 | Thumb opposition | `thumb_base.R_03` | Dynamic endpoint alignment axis in the thumb-base parent frame |
| 4 / 5 / 6 | Index MCP / PIP / DIP flexion | `index_01.R_017` / `index_02.R_018` / `index_03.R_019` | Channel 4 and 7 both affect `index_01.R_017` |
| 7 | Index spread | `index_01.R_017` | Signed palm-normal axis computed from wrist, MCP, and endpoint geometry |
| 8 / 9 / 10 | Middle MCP / PIP / DIP flexion | `middle_01.R_025` / `middle_02.R_026` / `middle_03.R_027` | Channel 8 and 11 both affect `middle_01.R_025` |
| 11 | Middle spread | `middle_01.R_025` | Signed palm-normal axis computed at runtime |
| 12 / 13 / 14 | Ring MCP / PIP / DIP flexion | `ring_01.R_033` / `ring_02.R_034` / `ring_03.R_035` | Channel 12 and 15 both affect `ring_01.R_033` |
| 15 | Ring spread | `ring_01.R_033` | Signed palm-normal axis computed at runtime |
| 16 / 17 / 18 | Little MCP / PIP / DIP flexion | `pinky_01.R_041` / `pinky_02.R_042` / `pinky_03.R_043` | Channel 16 and 19 both affect `pinky_01.R_041` |
| 19 | Little spread | `pinky_01.R_041` | Signed palm-normal axis computed at runtime |

The CSV also records all non-primary native bones and the driver-derived flex owner. `hand.R.001_011` is assigned the average of index, middle, ring, and little MCP curl. It has no independent palm-arch channel, so **independent palm arch is UNSUPPORTED** by this 20-channel contract. Controls are visual rig channels, not 20 measured human joint DOFs.

## Axis and measurement definitions

- **Flexion:** the CSV's numeric axis and angle are computed per bone from `inverse(openLocal) * closedLocal`, with Unity's sign-canonicalization rule. The axis is the local open-to-closed quaternion delta axis; the angle is the authored full sample delta in degrees, not a measured anatomical ROM.
- **Spread:** the runtime axis is calculated from the palm plane formed by wrist→middle MCP and index MCP→little MCP, signed toward each finger's away-from-neighbor direction, then transformed to MCP-local coordinates. The existing trace does not record the resulting per-side numeric axis vector, so the corresponding CSV cells contain the rule rather than a fabricated value.
- **Opposition:** control 3 rotates `thumb_base.R_03` using `Quaternion.FromToRotation(thumbTip - pivot, indexTip - pivot)` in the thumb-base parent frame. Its axis changes with the current pose; there is no single constant axis to report.
- **Profile binding fields:** the driver uses the binding records for centered spread/opposition assignment. Non-centered flex ownership is assigned by bone-name rules in `NativeFlexControlForName`; the serialized `ControlBinding.influence` field is not consumed by `HandRigDriver`.
- **Coordinate and units:** flex axis is in the per-bone local quaternion-delta frame; spread is computed in each rig root and mapped to MCP-local; opposition is in the thumb-base parent frame. Authored sample angle is degrees. Scene trace positions remain Unity units and are not converted to metres.

The existing trace is `SOFTWARE_ELENA_SCENE`, captured in Unity `2022.3.62f3c1` from `AnatomicalHandLab` on 2026-12-07, with 822 frames. Its source run record identifies `MotionTraceMeasuresWristLocalNonTargetBoneDisplacementOnActualElenaRigs` as passed (1/1, exit 0) against commit `0ba23ed6ffe0951f257b532fb212825a5eb2e35b`; the generator checks the run record, both trace hashes, and unchanged rig inputs through the current source commit. This is existing evidence, not a new Unity run. It is software input/readback through the Host/Router/Driver chain, not optical tracking or human measurement. Full run evidence is documented in [the A6 report](../A6-non-target-position-20261208/README.md).

## Reproduction and limits

From the repository root, run:

```powershell
python evidence/Neuralife/A2-control-bone-map-20261208/build_map.py
```

The script parses the checked-in Unity YAML profile, verifies the profile GUID referenced by both prefabs, checks the skeleton-export source/output hashes, joins the profile paths to each exported transform hierarchy, and maps every weight index through the renderer's own `bones[]` array. It validates vertex coverage, all four legacy weight slots, index ranges, finite/nonnegative weights, per-vertex sums, bilateral mesh identity, and named landmark distances. It also decompresses the existing trace, checks left/right paths and bindings, verifies the trace run/integrity records and rig-input equivalence to the tested commit, and mirrors the named flex-owner rule from the inspected driver source. It emits the CSV plus `audit-manifest.json`. This remains a static data audit; it does not execute Unity or the C# driver. The generator SHA-256 and all source/output hashes are recorded in the manifest.

Remaining evidence needed for acceptance:

- Capture the four per-side numeric spread axes and pose-dependent opposition axes from the live Elena scene, with coordinate frame, units, and frame IDs.
- Establish whether a dedicated left profile is required; the current left and right prefabs share the same profile asset and bone paths.
- Validate the 26-joint tracking-to-20-control retargeting separately, including partial validity and loss recovery.
- Produce the requested current-branch EditMode/PlayMode XML, actual Elena IK target residuals, bilateral comparisons, negative cases, and trajectory hashes after the formal `SAFE_STOP` gate is legitimately resolved.
- Measure whether the shared palm closure or any other helper motion causes non-target coupling. This map alone does not prove independent channel behavior.

No Unity run, optical capture, human measurement, or bone write was performed while generating this artifact.
