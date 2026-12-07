# B1 asset and rig GUID audit

**Audit date:** 2026-12-07 · **Working branch:** `codex/upper-limb-game03-r75-posture-matrix` · **Working HEAD:** `3719d0d1bdd3c8a28661b6337ab2fcce411c399a`

This is a read-only audit of the pinned baselines, current Game03 full-body rig, and local Game04 VirtualHand snapshot. No prefab, source model, skin, bind pose, or GUID was changed.

## Baseline lineage

| Reference | Exact revision | Relation to current HEAD | Finding |
|---|---|---|---|
| Production code baseline | `a0fb6473cadd44de2255b57c502783893540dea2` | Not an ancestor | This is a separate source lineage; do not merge it wholesale into the selected body reference. |
| Full-body reference | `50a69610f9e31c1f588e11db49360a1c883a38ef` | Ancestor | The current Game03 branch is based on the designated full-body repair lineage. |
| Game03-Integration local/remote | `b8fbd433c06519ba95c3847d489f25c5e634d4ac` | 27 commits behind `codex/game03-integrated-repair` | Local and origin integration refs point to the same commit; it was not used as the human-rig source. |
| Game04 local project | `2e317d75709a1d87b862deb0d220ba71c7ee82de` | Separate Unity project | Worktree was clean during the read-only audit. |

The two pinned references are not in one ancestry chain. `AvatarBodyCalibration.cs`, `ElenaWristAligner.cs`, `SeatedArmSolver.cs`, `SeatedArmPreview.cs`, `neutral_adult_avatar.fbx`, and its importer metadata have identical contents across the production baseline and full-body reference. `HandJointRetargeter.cs` differs between the two revisions; the selected current branch matches the full-body reference version. `FullBodyPoseController.UpperLimb.cs` and the Game03 optical-hand adapter are present on the selected full-body branch but absent at the production-baseline revision. The current branch adds those pieces without replacing the source FBX.

The only `SeatedArmSolver.cs` source change since `50a6961` is exposing the existing `ReachToleranceMeters` constant as public; its value and solve behavior are unchanged. The other recent upper-limb additions are recorded in Git history after the reference revision.

## Game03 / Game04 body asset identity

| Asset | Game03 | Game04 | Result |
|---|---|---|---|
| Full-body FBX GUID | `bc0657080d058d74da38d7d00f7cb258` | `bc0657080d058d74da38d7d00f7cb258` | Same importer GUID |
| Full-body FBX SHA-256 | `96F985BC1E4597F4437802A3629A4FEEA9511B2035A23AD29E4576743BAB870A` | Same | Byte-identical source model |
| First-person body prefab GUID | `a48935113e7af7840b0d62fac438835e` | `a48935113e7af7840b0d62fac438835e` | Same Unity asset GUID |
| First-person body prefab SHA-256 | `C891D5049174726D9404972FAEC8E3F7FA11DE485AC72BE5C3C196ACF51507DC` | `967EDFB563F9FC43F89627F55C4918A522CE74C7A1BC2D3251C20742B8A97121` | Serialized prefabs differ |

Both prefabs reference the same six upper-limb transform file IDs from the FBX:

| Serialized controller field | Shared FBX transform file ID |
|---|---:|
| `leftUpperArm` | `2650860204396056613` |
| `rightUpperArm` | `3705155824905277347` |
| `leftElbow` | `6440400560480819123` |
| `rightElbow` | `4285736706879859339` |
| `leftWrist` | `2347923834520870819` |
| `rightWrist` | `9002159797863455307` |

The Game03 prefab YAML has 14 GameObjects / 68 transforms; the Game04 prefab has 13 / 67. Matching FBX bytes, FBX GUID, prefab GUID, and six controlled bone IDs establish asset identity for the arm references, but do not establish that every serialized component or runtime binding is identical. The current-branch Unity `AssetDatabase` bone-name/path comparison is now recorded in [`asset-rig-guid-audit/assetdatabase-comparison.md`](asset-rig-guid-audit/assetdatabase-comparison.md); runtime adapter behavior remains a separate gate.

## Runtime source divergence

`AvatarBodyCalibration.cs` is byte-identical between the audited Game03 and Game04 snapshots. The following source files are not byte-identical: `FullBodyPoseController.cs`, `SeatedArmSolver.cs`, `SeatedArmPreview.cs`, `FirstPersonWrist.cs`, `ElenaWristAligner.cs`, and `HandJointRetargeter.cs`. The same-named `StreetTrackedHands` class is present in Game03 and was not found in the audited Game04 snapshot. `UpperLimbCore` currently lives in the Game03 project; a single shared runtime consumed by both games is not yet established.

## Previously accepted continuity source

The separate GLM-H06-020 Game04 branch is `f7330e88968dab595b2b14e97422658f4ab72624`. It contains `WristArmContinuity` and its 11-test EditMode suite. The exact evidence file `evidence/GLM-H06-020/rework2-editmode.xml` reports **11 passed / 0 failed** at `2026-12-01 14:04:35Z`. SHA-256 values from that source snapshot:

- `WristArmContinuity.cs`: `6CB1E81DC6DF7EF03BCE42198CFAA8843335B89C7E574A3E8E832C5C88555659`
- `WristArmContinuityTests.cs`: `2E0F50B4308A0557F3472FDBAC142EF6EB3B5C1D1462F325F6990EC942094CAE`
- `rework2-editmode.xml`: `7612637305153DB4918748EE8DE1CB8476F8B3331521CBE29046B25B20A866C7`

The production baseline `a0fb647` also contains `WristArmInvariantHarness.cs` (blob `d492a8d71036aa5c767c83a2faa3978d96e331ca`) and its `.meta` (blob `0ef6bd25bf6f5dc33f24f251fe4722f165884596`). Neither continuity class is currently present in the Game03 `50a6961`-based working tree. The H06 11/11 evidence is a pure C# anchor-space guard test, not a PlayMode proof of actual Game03 bone response. Its default 20°–180° elbow interval and 0.30/0.26 m presentation lengths must not be interpreted as clinical ROM or patient measurements.

## Next integration gates

1. Keep `50a6961` as the human-rig source and keep `a0fb647` as a separate production-code reference; transfer only reviewed files with matching GUID and ownership checks.
2. Restore or adapt the accepted continuity guard only as a diagnostic over actual `FullBodyPoseController` shoulder/elbow/wrist bones, using each avatar's sourced calibrated lengths and explicit ROM profile. Preserve the original 11/11 XML as historical evidence and rerun the cases in the current Game03 project.
3. **Static prefab audit completed for the current Game03 and Game04 snapshots.** The six arm bindings and the selected palm/wrist/hand transform paths resolve to matching source GUIDs and local file IDs. The two full-body prefab files still differ, and Game03/Game04 hand-tracking adapters are not equivalent; see the linked comparison report.
4. Consolidate runtime ownership and APIs before Game04 integration. Keep `FullBodyPoseController` as the bone writer and the existing `HandInputRouter` as the only virtual-hand route. The current Game03 synthetic OpenXR callback → bilateral controller → hand-router path is revalidated in [`scene-runtime/R86`](scene-runtime/R86/). Verify the shipping first-person player camera and the Game04 production scene against the same shared runtime.

The wrist FE/RU PlayMode evidence added on the current branch is at `evidence/B2/anatomical-frames/wrist-playmode-results.xml` and drives the saved Game03 prefab through the shared IK installer. It uses synthetic FK-generated input, so the audit does not claim anatomical tracking or clinical validation.
