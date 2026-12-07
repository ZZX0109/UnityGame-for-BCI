# GLM-H01-103 reviewer source freeze

Freeze date: 2026-12-08 (Asia/Shanghai)

Candidate: `agent/glm-h01-103@0f19c5af02b8515704952b9550dbb9ff010e94a3`

Review branch: `codex/review-h01-103-source-freeze-20261208`

## Frozen fixture identities

| Side | Candidate computed sidecar | Reviewer-frozen SHA256 |
| --- | --- | --- |
| Left | `evidence/GLM-H01-103/computed-reference-sha256-L.txt` | `5527ed8341864b73c670957ccd77414813dede13c823e8c7cbdf04fe42ed5a14` |
| Right | `evidence/GLM-H01-103/computed-reference-sha256-R.txt` | `5527ed8341864b73c670957ccd77414813dede13c823e8c7cbdf04fe42ed5a14` |

The values were read from the two committed sidecars at the exact candidate SHA and copied into reviewer-owned files in this separate worktree. They are identical in the candidate tree. This is consistent with the candidate receipt's statement that both prefab sides use the same mesh source.

## Independent source identity cross-check

- Candidate worktree was clean at `0f19c5af02b8515704952b9550dbb9ff010e94a3`; its source files were not changed.
- Source GLB SHA256: `3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58`.
- The independently maintained R20 Unity export `Elena_SkinningBindings.json` has SHA256 `88f6f556c58a1b1b2007a32fe51aa8a2474932b390cc24b5274b80e8448343e3`. It maps both sides to the same mesh path/GUID and 16,330-vertex, 69-bone mesh; bone names, raw bindpose arrays, and per-vertex weight rows match across sides.
- The candidate hash function covers baked reference vertices, triangle indices, affected/non-target/seam index masks, shared mesh bindposes, weights, and ordered bone names. The R20 export cross-check supports the shared mesh/rig identity used to select the same frozen hash for both sides.

## Scope and remaining verification

This freezes the reference identity only. It does not accept the stretch correction, change an Elena asset, or claim that the measured deformation improves. The review branch is based on the exact candidate commit and adds only the two reviewer-owned hash files and this receipt. No Unity process or test was run because the formal scheduler remains `SAFE_STOP`; the candidate still needs to consume these files in its required independent rerun and retain its negative controls before Codex can assess the repair result.
