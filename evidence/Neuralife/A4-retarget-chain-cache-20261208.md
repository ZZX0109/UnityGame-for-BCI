# A4 HandJointRetargeter chain cache

## Baseline and scope

- Branch: `codex/neuralife-a4-h05-ik-integration-20261208`
- Base HEAD before this change: `282904f4e4a6f5e32758fe57572a36d9223a8202`
- Production baseline: `a0fb6473cadd44de2255b57c502783893540dea2`
- The current A4 branch was clean and matched its GitHub branch before editing.
- Scope: cache the existing finger-to-joint mapping in `HandJointRetargeter`; preserve the 26-joint input, 20-control output and existing provider/router/host/composer/driver chain.

## Change

`FillControls` calls `FingerCurl` once for each of five fingers. Before this change, every `FingerCurl` call called public `ChainOf`, which allocated one array. The hot path therefore allocated five short chain arrays per hand per processed legacy frame. `FingerCurl` now reads one private static table initialized once. Public `ChainOf` returns a clone, preserving the fresh caller-owned array behavior.

Added `FingerCurl_UsesCachedChainWithoutExposingMutableMapping` to verify that mutating a public chain copy leaves the cached mapping intact and that the measured proximal segment still contributes to the same curl value.

## Verification and limits

- Pre-change and post-change `git diff --check`: passed; post-change check exited 0.
- Unity EditMode/PlayMode/build: not run. The formal scheduler is `SAFE_STOP`; the current CODEX-H02-110 task spec also forbids Unity verification until that gate is lifted.
- XML and runtime evidence: none generated for this change.
- Allocation result: five per-frame chain-array allocations removed by source-path analysis; no profiler or timing measurement was run. Other per-frame arrays in `XRHandsPoseProvider` remain out of this change.
- Actual Elena bilateral movement, optical tracking, retargeting accuracy and end-to-end control remain unverified by this change.
