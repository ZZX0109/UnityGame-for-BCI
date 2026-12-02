
## r5 (hb-20261202-2020) - independent-loss scene autoplay + refusal filter routing + last-arriving bad frame

Review: "独立测试左失 12、右失 0，旧时钟 1 拒绝。实际场景仍自动用双侧同失 fixture。拒绝帧仍传给 filter.ProcessWithRotations 并更新 lastFrameTime，测试把坏帧放在最后。"

**Fixes**

1. SCENE AUTOPLAY uses the accepted independent-loss scenario: `autoBuildAndPlay` now builds `BuildIndependentLossFixtures()` (left loses 12 frames while the right streams 0 missing + one stale refusal), NOT the both-sides standard draft. Test `R5_SceneAutoPlay_UsesIndependentLossScenario` asserts right.missing == 0, left.missing == 12, left.refused == 1.
2. REFUSAL ROUTING: a supervisor-refused frame reaches NEITHER `filter.ProcessWithRotations` NOR the `lastFrameTime` ledger — the filter state is untouched and the next accepted frame keeps a causal dt against the last frame the filter actually SAW. The output record still carries the typed refusal code.
3. BAD-FRAME-ARRIVES-LAST: new test `R5_RefusedFrameArrivingLast_LeavesFilterAndDtLedgerUntouched` appends the stale frame LAST in wall order (clock regressed to 0.001 s), plays the scenario, and asserts the typed refusal plus per-side ledger sums.

**Results** (Unity 2022.3.62f3c1, EditMode, XML tracked in evidence/)

- Targeted `Neuralife.VirtualHand.Tests.GLMH07103Tests`: **11/11 pass** (r5-results.json).
- Regression `Neuralife.VirtualHand.Tests`: **427/428 pass**; the single failure is the pre-existing -nographics avatar pixel baseline (unrelated).

