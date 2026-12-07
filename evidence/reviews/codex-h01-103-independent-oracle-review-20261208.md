# GLM-H01-103 independent geometry evidence review

Date: 2026-12-08 (Asia/Shanghai)

Candidate: local `agent/glm-h01-103@0f19c5af02b8515704952b9550dbb9ff010e94a3`
Review branch: `codex/review-h01-103-source-freeze-20261208`
Decision: `REVIEW_PENDING` remains appropriate. This is a static evidence review; no Unity process or test was run.

## Current source and evidence identities

| Item | SHA256 / identity |
| --- | --- |
| Current A_BLACKBOARD.md | `39E570D65819087ED02195FA42FB301424D7822DDE4FD092C84BF35139E9AA69` |
| Frozen task spec GLM-H01-103.v2.json | `53BC3C847A1DA822A80DDBAB498D4C5B5EAF119A8B704D14A71EF2B79CCC2A69` |
| Candidate GLMH01103StretchPreviewTool.cs | `3B2F9110B5CC77558E288C6B8D8A8A6972DB347BB0D1E912FB2364F60B30F0BD` |
| Candidate GLMH01103GeometryOracle.cs | `EE5C2CC46AA3ED41DF898F6C87CFE66A693E4867494768B0BAF2B0F28878DA8F` |
| Candidate GLMH01103GeometryOracleTests.cs | `D4AAF27D93E4347CCFF5B44F16A731BBCB9C5B879817ADB82AAACE5FBE2FEA26` |
| Candidate stretch-preview-receipt.json | `50800323851D2842F2B7139CDED9F3B4BE719FD30DB24B4D88B286EE5D58B701` |
| Candidate targeted-r18.xml | `6300AB7B0974D6AC8799A09A82C22A1D2FBC7E4C5942B44CCFDE27F6D73B3C40` |
| Candidate full-unfiltered-r18.xml | `3D4A49B14F30699383BB985D3DB16574184FCEDE249E2AC7641480F75865F679` |
| Reviewer-frozen and candidate-computed sidecar files (each) | `CA7F3BA9B1F247C0F5DFA3DB953E448FAB66EF5B0DAF7AF1C66FCF68F768B89E` |

The persisted XML roots report targeted `30/30` and full EditMode `174/174` passed. These are candidate-submitted receipts, not an independent rerun. The local candidate commit is the parent of this review branch; `git ls-remote origin refs/heads/agent/glm-h01-103` returned no public branch tip at this review.

## What the source establishes

- `GLMH01103StretchPreviewTool.RunPosture` instantiates the real left/right Elena prefabs and bakes an uncorrected reference after applying each authored posture but before injecting the index-bone stretch defect. It then bakes the defect and calls the task-owned mesh correction. The receipt contains eight left/right, four-posture results and image hashes. This is actual software Elena `BakeMesh` work, not a synthetic-human claim.
- The candidate's synthetic negative-control suite uses an eight-vertex mini-rig for the disabled-corrector and global-shrink cases. The real-prefab preview tests assert candidate-produced gate values; they do not independently recompute those negative controls on the Elena baked mesh.
- The candidate computes the real fixture identity during its preview run. Reviewer-owned `reviewer-frozen-reference-sha256-{L,R}.txt` files exist, but their contents are byte-identical to the candidate `computed-reference-sha256-{L,R}.txt` sidecars. That freezes identity against later drift; it does not independently establish the per-pose reference vertices or vertex masks.
- The real before-pose reference is generated before the injected defect and before correction, so it is independent of the corrector's output. The remaining gap is that the reviewer has not frozen and independently consumed the raw per-side, per-pose reference geometry/masks, nor independently run the actual-Elena no-op and global-shrink counterexamples through a separate oracle.

The current blackboard still lists `GLM-H01-103` as `REVIEW_PENDING`. The candidate source and receipts show meaningful real-prefab work, but they do not close the independent-acceptance requirements in `GLM-H01-103.v2.json`.

## Additional static mask concern

In `Assets/VirtualHand/Scripts/H01/GLMH01103StretchPreviewTool.cs`, `SeamIndices` checks that a vertex has a positive palm weight, but its `hasFinger` predicate checks only whether any of the four `boneIndex` slots names a finger bone. It does not require the corresponding `weightN` to be positive. A zero-weight, unused slot can therefore admit a vertex to the seam mask. The neighboring `IndicesWithAnyWeight` and `IndicesWithNoWeight` helpers do guard each slot by its weight.

The persisted posture receipt reports `seamMax: 0` but no seam-mask cardinality. That value alone cannot establish that a meaningful set of vertices was measured. This review did not run Unity or independently inspect runtime bone weights, so it does not claim the current Elena mask is empty or overinclusive. Acceptance evidence should include the per-side/per-pose seam-mask count and an independently checked mask; the candidate predicate should also ignore zero-weight slots.

## Required next evidence

1. In reviewer-owned code, capture and freeze the defect-free `BakeMesh` reference for both sides and all four poses, with vertex order, triangle topology, affected/non-target/seam masks, source asset identity, and a content digest.
2. Implement a separate evaluator that consumes only those frozen fixtures and independently measures affected corresponding-vertex RMS/P95, edge/area strain, seam and non-target movement, shrink, and intersection delta in world metres.
3. Report the seam-mask cardinality for every side/pose, validate its membership from positive skin weights, and include it in reviewer-owned fixture evidence.
4. Run actual-Elena counterexamples with correction disabled and with a global shrink; both must fail that evaluator. Then independently run the correction path on all required poses/sides and preserve exact XML, logs, PNGs, and SHA256.
5. Re-run only after the formal scheduler leaves `SAFE_STOP`; do not edit or publish the GLM candidate branch under this review task.
