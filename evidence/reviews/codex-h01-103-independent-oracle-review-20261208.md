# GLM-H01-103 independent geometry evidence review

Date: 2026-12-08 (Asia/Shanghai)

Candidate: local `agent/glm-h01-103@0f19c5af02b8515704952b9550dbb9ff010e94a3`
Review branch: `codex/review-h01-103-source-freeze-20261208`
Decision: `REWORK` is recommended. This is a source-level review; no Unity process or test was run because the scheduler is SAFE_STOP.

## Current source and evidence identities

| Item | SHA256 / identity |
| --- | --- |
| Current A_BLACKBOARD.md at BCI-Game `codex/virtual-hand@4c6fedf` | `9DCD22DE74C605F88F9C5C53B0A952DBEEFA94125729DF539C625701BEE0B244` |
| Current task spec GLM-H01-103.v2.json at the same management commit | `64285DF2DF0801E34636E22101B1832113C2D48DA57EEAB5FBBC1808AEF87B12` |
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

The current remote management head was rechecked at `BCI-Game/codex/virtual-hand@4c6fedf24f2ae63f7b945bc4e386ed579092ac22`; its A-board still lists `GLM-H01-103` as `REVIEW_PENDING`. The candidate source and receipts show meaningful real-prefab work, but they do not close the independent-acceptance requirements in the current v2 spec. The recorded one-time 72-hour start gate ended at `2026-12-03T10:51:17+08:00` and says it does not auto-renew; the scheduler snapshot's last tick was `2026-12-03T10:15:05+08:00`, with control reason “formal cycle remains unauthorized.” No Unity test or scene run was performed in this review.

## Independent source-mesh mask audit

The read-only standard-library audit in `evidence/reviews/audit_elena_glb_skinning.py` parses the source GLB `JOINTS_0`/`WEIGHTS_0` arrays. Its JSON output is `evidence/reviews/h01-103-elena-r-skinning-mask-audit.json`. The asset SHA256 is `3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58`; the Git blob is `0847a240524bf97e11ae9ff532d6109817229413` both at production baseline `a0fb6473cadd44de2255b57c502783893540dea2` and this review branch. Its `.meta` blob also matches (`a51e93507d93bac5ef62ea77c9758b9927b5940b`). The parsed skin has 69 joints and one 16,330-vertex primitive. Optional `--rig-mapping` mode consumed the production CSV (blob `4ce1e1e982a9d0f3a888fc194a80d8c35df68aa9`, SHA256 `c10d21ed42710d5a0d6e53264aa7ac034a26b82dbbc606bce6165dbffca4cbd5`) and resolved all 42 binding rows across 20 channels per side; this is direct skin-weight coverage, not a dynamic response test.

The candidate prefix `hand.R.001` matches source joint slot 14, `hand.R.001_011`, which has zero positively weighted vertices. The candidate source-slot rule and the positive-weight version of that mask both select zero vertices. In contrast, `hand.R_02` at slot 2 has positive weights on 3,154 vertices, and `pulse.R_01` at slot 1 has positive weights on 2,619 vertices; 2,619 vertices carry positive weights from both. The persisted `seamMax: 0` therefore has no source-GLB vertices to score under the candidate's selected palm joint. Its `SeamIndices` documentation says “palm-wrist,” but the predicate looks for `hand.R.001` plus finger bones and selects neither `hand.R_02` nor `pulse.R_01`. The non-empty hand/pulse weight overlap is a candidate region to review, not yet a validated seam mask.

This audit proves source-GLB accessor membership only. It does not prove Unity imported `SkinnedMeshRenderer.bones` and `BoneWeight` preserve the same slot mapping, nor measure imported `BakeMesh` output. The candidate's `hasFinger` predicate also ignores `weightN` when checking its four bone-index slots; this can overinclude vertices in other weight layouts, though the source audit found no such false positive for this asset because the selected palm joint has no positive weights. Runtime slot mapping and per-side/per-pose counts remain required after an authorized Unity run.

## Required next evidence

1. In reviewer-owned code, capture and freeze the defect-free `BakeMesh` reference for both sides and all four poses, with vertex order, triangle topology, affected/non-target/seam masks, source asset identity, and a content digest.
2. Implement a separate evaluator that consumes only those frozen fixtures and independently measures affected corresponding-vertex RMS/P95, edge/area strain, seam and non-target movement, shrink, and intersection delta in world metres.
3. Derive and freeze a non-vacuous palm-wrist region from the correct imported bone mapping; report per-side/per-pose mask counts and validate membership from positive weights. Preserve the source audit as supporting evidence, not as a substitute for imported `BoneWeight` or `BakeMesh` evidence.
4. Run actual-Elena counterexamples with correction disabled and with a global shrink; both must fail that evaluator. Then independently run the correction path on all required poses/sides and preserve exact XML, logs, PNGs, and SHA256.
5. Re-run only after a new authorized start gate; do not edit or publish the GLM candidate branch under this review task.

## Disposition update — 2026-12-08

The candidate's seam gate does not establish the palm-wrist seam requirement in GLM-H01-103.v2:

- The spec requires a palm-wrist seam gap in metres. GLMH01103GeometryOracle.Evaluate sends SeamIndices to GLMH01103RegionError.Measure, which computes corresponding-vertex displacement from the reference, not a gap between the wrist and palm boundaries.
- An empty seam list returns Count, RMS, P95 and Max as zero. Evaluate does not reject Count=0 and only gates on Seam.Max, so an empty mask passes the seam check.
- The candidate selector labels hand.R.001* plus finger-base weights as the palm-wrist seam. The source GLB audit finds zero positively weighted vertices for hand.R.001_011 (slot 14); the anatomically named hand.R_02 and pulse.R_01 have positive weights. The candidate receipt reports seamMax=0 for all eight side/posture rows but does not report seam vertex counts.
- Unity-imported slot identity remains unverified, so the source GLB result alone does not prove the imported mask count. The candidate nevertheless lacks evidence that the evaluated seam mask is non-empty or that the measured quantity is a seam gap. This is an acceptance failure, not a reason to infer a passing seam from zero.

Required rework: derive the seam region from the imported mesh's positive weights and validated bone mapping; report nonzero mask counts for each side and posture; measure the actual palm-wrist gap in metres; and make the oracle fail when a required region mask is empty. Preserve the current candidate branch and assets.

No Unity execution or acceptance rerun was performed because the formal scheduler remains SAFE_STOP. The submitted XML files are candidate evidence only.
