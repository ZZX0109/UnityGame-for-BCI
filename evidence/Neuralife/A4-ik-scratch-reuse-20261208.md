# A4 fingertip IK scratch-buffer reuse

## Baseline and scope

- Branch: `codex/neuralife-a4-h05-ik-integration-20261208`
- Base HEAD: `0f3ba6c48a84fedec58a25e9e2f984d6c2a9cf55`
- Production baseline: `a0fb6473cadd44de2255b57c502783893540dea2`
- Scope: reuse temporary storage inside the existing `FingertipIkPoseProvider`; no second IK implementation and no changes to the authorized Host → Router → Composer → Driver bone-write chain.

## Change

The provider now creates its DLS scratch buffers once with the provider instance and reuses them across calls and iterations. This covers parameter and restart vectors, FK position buffers, Jacobian columns, residuals, the Gram matrix, the candidate solution, and the augmented linear-system matrix. The solve path also replaces per-call target/DOF `HashSet` and restart `List` allocations with a five-bit digit mask, a reusable DOF mask, and fixed restart buffers.

The provider serializes access to its reusable scratch storage with a private lock. The fresh result object, fingertip result array, and a copied array returned through the existing `Controls` property remain independent outputs by design. Source inspection found no new array/list/set construction inside the DLS solve or iteration loops. Provider construction allocations remain unchanged.

## Verification and limits

- `git diff --check`: passed.
- Static source review: confirmed the solve and DLS iteration paths use provider-owned buffers; call sites for `RunDls`, `BuildJacobian`, and `SolveSymmetric` were checked.
- Unity compilation, EditMode/PlayMode tests, build, scene run, and XML: not run or produced. Formal scheduling remains `SAFE_STOP`, and the active H02-110 task constraint disallows Unity verification at this gate. The pivot-row regression remains present but unexecuted.
- No Profiler capture or runtime timing was collected. The allocation reduction is based on source changes and does not establish a measured frame-time improvement.
- No actual Elena Transform, optical tracking, bilateral isolation, or end-to-end runtime acceptance evidence was produced.
