# Neuralife R17 Unified Integration Report

See [R17 Astra integration repair](R17-Astra-Repair.md) for the current scenes,
source GLB audit and fresh validation. The results below describe the earlier
`493ffd2` integration.

## Build identity

- Branch: `codex/virtual-hand-cycle01-r17-integration`
- Baseline: `e9a30c710f32e0d7acf1cc163eee62a8a7867d28` (`codex/virtual-hand-cycle01-r16-capability`)
- Astra H09 source: `b026822b34394cb25fc307a97db025b8ebdc4770`
- Codex H01 source: `da3b8b1d9bf2d7072ac131aae679d4afa9d009d6`, excluding its older duplicate geometry package
- H10 translation source: `cd46589d55a17585bb90cefe4cac80d00c8eea2c` plus `7f0c46e1ec5333f25f78d6c155fa57a936339c4a`
- H10 rotation source: `109a1dd50c7bd07120ea08ebd5c24a70ef16c929` plus `b8b2939235e4057bb44b72f294ed4cf417e8a2ff`

## Unified architecture

1. The R16 control, contact, ownership, bimanual ordering and software-only grasp command layers remain intact.
2. Astra H09 provides the sole arbitrary surface projection, Elena deformed-skin sampling and deterministic geometry export path.
3. Codex H01 provides the complete read-only Elena hierarchy and per-renderer skin binding export.
4. H10 translation and rotation labs share one rigid palm-frame math implementation and the same finite-time, unit-positive-scale and quaternion rules.
5. No geometry sample is converted into contact, grasp, ownership or physics authority.
6. No Rigidbody joint, forced attachment, bilateral physics constraint or grip-force inference is enabled.

## BindPose review

The exporter preserves every original `Mesh.bindposes[i]`, `SkinnedMeshRenderer.bones[i]`, per-renderer index, source matrix SHA-256 and source asset identity. R17 also stores the current bone local-to-world/world-to-local matrices and renderer local-to-world matrix so the comparison can be independently recomputed.

The generated `Assets/VirtualHand/Exports/ElenaSkeleton/BindPose-Divergence-Review.md` classifies all 138 renderer-binding pairs. The 136 differences are retained as evidence of import/bind-time scale or current-prefab pose context. None is written back to a mesh or prefab.

## H09, H01 and H10 status

| Task | R17 status | Evidence |
|---|---|---|
| H09 surface geometry and Elena skin sampling | Integrated | `GraspGeometryLabTests`, scene, prefab and NDJSON source fixture |
| H01 full Elena skeleton and per-renderer binding inventory | Integrated | `ElenaSkeletonExporterTests`, v2 skinning export and divergence review |
| H10 palm translation | Integrated | `PalmTranslationLabTests`, shared rigid palm frame |
| H10 palm rotation | Integrated | `PalmRotationLabTests`, q/-q-safe geodesic and observability labels |

## Remaining boundaries

- `JointCommandComposer` is not yet in the production router path. See `JointCommandComposer-Integration-Review.md`.
- H09 geometry validity remains an experiment observation and does not grant contact or grasp authority.
- H10 uses software fixtures and Transform readback. Hardware tracking, real object pose and human trials remain unverified.
- Physical constraints remain disabled pending contact timing, Source Epoch revocation and single-ownership proofs.

## Test evidence

All suites were re-run with Unity `2022.3.62f3c1` on 2026-12-01. The launcher exit code was `0` and the NUnit XML result was `Passed` for every command.

| Revision | Platform | Command summary | Result | Evidence |
|---|---|---|---|---|
| R16 baseline `e9a30c7` | EditMode | `Unity.exe -batchmode -force-d3d11 -projectPath <R16> -runTests -testPlatform EditMode` | 471/471 passed | `r16-editmode.xml`, `r16-editmode.log` |
| R16 baseline `e9a30c7` | PlayMode | `Unity.exe -batchmode -force-d3d11 -projectPath <R16> -runTests -testPlatform PlayMode` | 81/81 passed | `r16-playmode.xml`, `r16-playmode.log` |
| R17 final | EditMode | `Unity.exe -batchmode -force-d3d11 -projectPath <R17> -runTests -testPlatform EditMode` | 491/491 passed | `r17-editmode-final.xml`, `r17-editmode-final.log` |
| R17 final | PlayMode | `Unity.exe -batchmode -force-d3d11 -projectPath <R17> -runTests -testPlatform PlayMode` | 119/119 passed | `r17-playmode-final.xml`, `r17-playmode-final.log` |
| R17 final | Elena targeted | Same command with `-testFilter Neuralife.VirtualHand.Tests.ElenaSkeletonExporterTests` | 5/5 passed | `elena-targeted.xml`, `elena-targeted.log` |

R17 adds 20 EditMode tests and 38 PlayMode tests relative to the freshly re-run R16 baseline. One of the PlayMode additions is the R17 shared-frame rejection check added during integration. Test-generated rewrites of unrelated diagnostic scenes and H05 fixtures were removed from the worktree and are not part of the R17 commit.
