# Elena native binding influence audit

Baseline: `codex/virtual-hand-r20-demo-integration` at `a0fb6473cadd44de2255b57c502783893540dea2`.

The runtime now applies `ControlBinding.influence` to explicitly bound curl bones, centered spread bindings, and thumb opposition. Unbound animated bones retain the existing name-based fallback. Influence is clamped to the serialized profile range `[0, 2]`.

## Targeted EditMode results

Unity `2022.3.62f3c1`; tests instantiate the imported left and right Elena prefabs and measure actual `Transform.localRotation` readback. Rotation deltas are degrees relative to each hand's neutral pose; these are visual rig measurements, not measured human joint angles.

- `NativeBindingInfluenceScalesFlexSpreadAndOppositionOnRealBones`: **Passed (1/1)**. At influence `0.5` versus `1.0`, both hands measured PIP flexion `46.6041° / 93.2081°`, MCP spread `5.0000° / 10.0000°`, and thumb opposition `17.9627° / 35.9255°`; each half/full ratio was `0.5000`.
- `SpreadAndThumbOppositionHaveIndependentAnatomicalEffects`: **Passed (1/1)** on both hands using the authored profile weights.
- `RealElenaTwentyChannelPerturbationsProduceInfluenceMatrices`: **Passed (1/1)** on both hands. Updated actual-bone matrices and coverage are in `../../cycle01-kimi/`; its Unity XML is `twenty-channel-matrix.xml`.
- `NegativeControlsDetectDeliberateMappingFaultsAndRejectInvalidInput`: **Passed (1/1)**. All eight negative controls passed; current opposition endpoint distance changed from `0.1061597 m` to `0.07164664 m`. Its Unity XML is `negative-controls.xml`.

The left/right half-to-full readbacks are tabulated in `influence-readback.csv`. No formal experiment cycle or cross-module integration run was started; the scheduler remains `SAFE_STOP`.
