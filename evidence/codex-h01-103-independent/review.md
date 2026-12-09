# GLM-H01-103 independent geometry review

Reviewer: Codex. Candidate baseline: `7b985415a0f3543e602f7acba6edc736f14555f5` (GLM); reviewer worktree branch: `codex/h01-103-independent-review-20261209`. Candidate worktree and reviewer baseline were clean before this test. No production source, Elena asset, Host, Router or Driver was changed.

## Frozen source assets

| Asset | SHA-256 |
| --- | --- |
| `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab` | `5fc52c133b72ec7695ef59c9d4166f39d152a9cf84b0a6615eb94aaa172351e6` |
| `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab` | `7f68d05e21cc7328574f220de51426c69f6e9be1340da19d6758cceaf36f7dbb` |
| `Assets/VirtualHand/Models/ElenaFF/ElenaHand_R.glb` | `3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58` |

Both prefab instances resolve to this same imported glB mesh, but the prefab files differ. The independent test checks these hashes before the geometry assertions. It instantiates both prefabs, bakes raw/defected mesh snapshots at rest, flexion, opposition and grasp, moves the real index_02 bone world segment to 1.5×, calls only the candidate's public `CorrectRealStretchOnMesh`, and computes its own per-vertex RMS, non-target/wrist region, surface area, edge-length and size metrics. It uses the candidate intersection census as a secondary topological cross-check; raw and repaired are each 65, with no new intersections reported.

## Reproducible results

| Filter | Result | Exit | Evidence |
| --- | --- | ---: | --- |
| `Neuralife.VirtualHand.Tests.CodexH01103IndependentGeometryTests` | 8/8 PASS | 0 | `targeted-final.xml` |
| `Neuralife.VirtualHand.Tests.GLMH01103GeometryOracleTests` | 12/12 PASS | 0 | `geometry-oracle.xml` |
| `Neuralife.VirtualHand.Tests.GLMH01103RuntimeTests\|Neuralife.VirtualHand.Tests.GLMH01103RealSkinReadbackTests\|Neuralife.VirtualHand.Tests.GLMH01103StretchPreviewToolTests` | 24/24 PASS | 0 | `candidate-24.xml` |

Unity version: 2022.3.62f3c1; EditMode batchmode. Initial first-import run produced no XML despite exit 0, so only the three listed final, parseable XMLs count as test evidence. This avoids mistaking a compile-only Unity exit for a passed test.

On each of eight real-asset cases: 16,330 mesh vertices, 4,125 index-weighted affected vertices, 12,205 non-target vertices, and one corrected overstretched segment. Defected-versus-raw affected RMS was 0.1043186–0.1043191 renderer-local units; corrected-versus-raw RMS was 1.14×10⁻⁷–3.10×10⁻⁷. Non-target RMS and the reviewer-selected 100 vertices nearest the real wrist were 0. Total surface-area ratio was 0.99999994–1.00000001; maximum edge-length delta was at most 2.86×10⁻⁷. Disabled correction retained the full 0.1043 error; 0.9× global shrink produced 0.1065 non-target error. The reviewer test asserts these negative controls, all four postures on both sides, and preserved global size. Raw and repaired intersection census was 65/65 each case.

The candidate's 12/12 oracle tests independently rerun in this worktree cover its two-defect, mixed-weight, rigid/nonuniform-transform, empty-mask, disabled-corrector and global-shrink paths. The candidate's 24/24 three-class suite verifies the saved preview route and real skin readback. Numeric geometry, not the dark screenshots, is the basis for this scoped result.

## Decision and limit

The v2 software rig-fix/preview acceptance gate is met for the frozen Elena asset and the injected index-chain stretch defect. This does not establish runtime use, physical hand dynamics, clinical benefit, or other assets. The intersection count is cross-checked through the candidate census; the independently calculated vertex, edge, area, wrist and negative-control metrics provide the primary nonauthor evidence. Acceptance may be recorded for **GLM-H01-103** with this scope and SHA, while production integration remains separate.
