# A6: wrist-local non-target bone displacement

This change adds one A6 motion-quality metric to the existing bilateral trace. It does not complete the broader A6 diagnostics stage or the Neuralife runtime goal.

## Baselines and code

| Reference | SHA | Use |
| --- | --- | --- |
| Production baseline | `a0fb6473cadd44de2255b57c502783893540dea2` | Verified ancestor of the candidate branch before this change |
| Candidate branch before change | `864b1f8996e290ec7d01e6421c2ad177d207cdc3` | Exact parent of this implementation |
| Tested implementation commit | `0ba23ed6ffe0951f257b532fb212825a5eb2e35b` | A6 diagnostic candidate; not merged into production |
| Optical-tracking reference | `50a69610f9e31c1f588e11db49360a1c883a38ef` | Reference only; not modified or imported here |
| Management baseline | `1cb689992dc5201bf4270dc0ecc9c94c66c58833` | Reference only; not modified here |

Files changed:

- `Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandMotionTrace.cs`: capture trace-start and per-frame bone origins in each side's current `FirstPersonWrist` local frame; export validity masks; compute the finite-pair non-target displacement RMS and its denominator; document the metric definition.
- `Assets/VirtualHand/Scripts/Runtime/Diagnostics/AnatomicalHandMotionTraceReplay.cs`: correct the existing replay SHA parameter typo that blocked Unity compilation (`expectedSha` to `expectedSha256`).
- `Assets/VirtualHand/Tests/AnatomicalHandResponseLabTests.cs`: add known-answer, NaN, all-target, and shape-mismatch coverage.
- `Assets/VirtualHand/Tests/PlayMode/AnatomicalHandResponseLabPlayModeTests.cs`: add a focused scene test against both Elena rigs, with invalid-input refusal and left/right isolation assertions.

The scene test observes one `VirtualHandHost`, one `HandInputRouter`, and two existing `HandRigDriver` components. The stimulus enters through the existing MANUAL route. No Host, Router, Driver, or second bone-writer chain was added or modified.

## Metric definition and scene result

For each bone origin, the trace stores its position relative to that hand's current wrist root. The metric is

`sqrt(sum(||currentWristLocalPosition - traceStartWristLocalPosition||^2) / N)`

where `N` is the number of finite baseline/current position pairs after excluding the selected channel's mapped bone paths on the target hand. In a unilateral trial, every bone on the opposite hand is non-target. Positions are read from the actual Elena transforms in the Unity scene. The unit is **Unity units**; no conversion to metres is assumed.

The PlayMode trial changed Left control channel 0 and recorded 822 frames from the real Elena scene assets. The trace contains 69 bones per hand and the channel-to-bone bindings used for the denominator.

| Side | Non-target denominator | Position displacement RMS | Interpretation |
| --- | ---: | ---: | --- |
| Left target | 68 of 69 | 0.0052910647 Unity units | One mapped target bone excluded; remaining finite bones measured |
| Right opposite side | 69 of 69 | 0 Unity units | No wrist-local position change observed during this left-only software input |

Before the accepted stimulus, NaN and out-of-range control values were refused and the accepted route revision stayed unchanged. These are software-scene observations, not human, device, optical-tracking, or clinical measurements.

## Validation

Unity `2022.3.62f3c1` ran the tests against commit `0ba23ed6ffe0951f257b532fb212825a5eb2e35b`:

- EditMode `MotionTrace_NonTargetPositionDisplacement`: **2 passed, 0 failed**. See [editmode.xml](editmode.xml) and [editmode.run.json](editmode.run.json).
- Elena scene PlayMode `MotionTraceMeasuresWristLocalNonTargetBoneDisplacementOnActualElenaRigs`: **1 passed, 0 failed**. See [playmode.xml](playmode.xml) and [playmode.run.json](playmode.run.json).
- `git diff --check`: passed before commit; the tested source tree matches the committed files.

The focused PlayMode case covers the real imported Elena transforms, mapping metadata, both sides, invalid inputs, and actual Host/Router/Driver counts. A separate longer MANUAL Synergy/replay PlayMode flow was not validated in this slice: a run reached the trace's automatic frame cap before the test's second trace-end call. Do not treat that replay flow as passing based on these focused results.

## Trajectory integrity

- Compressed trajectory: [motion-trace.json.gz](motion-trace.json.gz), 12,131,211 bytes; SHA256 `af497e3970eea22e43a604f32960c529ab2d861179205b227b90eb2c816bb2f1`.
- Decompressed JSON: 78,242,117 bytes; SHA256 `297622f3cac351962d1a7c3e8c16608e464802a922f2c0891cedc6843eceec80`. Gzip decompression reproduced this hash and byte count.
- Test XML hashes: EditMode `405927329bc328fd67d26ccda0ec623a3159cedeeef00b6e040682c22d8b73d0`; PlayMode `1a3df33f56a205a99fde3d24b68113963695e67f2170e9cfa75c3ab9a7ca770d`.
- [motion-trace.integrity.json](motion-trace.integrity.json) records the frame count, coordinate frame, units, denominators, side results, and hashes.

## Baseline metadata and independent recomputation

Schema-v2 traces now preserve, per side, the trace-start applied 20-channel vector, every bone's trace-start local XYZW rotation, and the routed source/source ID/epoch/revision. Together with the existing per-frame Transform and route readbacks, these baselines make target/non-target rotation RMS, opposite-hand control deviation, and the gated opposite-hand bone cross-talk metric independently recomputable. The replay reader still accepts both schema v1 and v2; the new side-metadata fields are ignored by replay.

The offline verifier checks archive and JSON integrity, recomputes wrist-local non-target position RMS and the control error, control error vector, slew-rate, legacy rate, and smoothness-proxy metrics, and recomputes baseline-derived metrics when the archive contains their baselines. Run it with:

```powershell
python evidence/Neuralife/A6-non-target-position-20261208/recompute_motion_trace.py evidence/Neuralife/A6-non-target-position-20261208/motion-trace.json.gz
```

The checked-in archive is schema v1 and predates the new baseline fields. Its 822 frames × 2 sides produce zero non-target-position mismatches and zero mismatches across 8,220 side/frame control-metric groups. The report sets `independentMetricCoverage.complete` to `false` and explicitly lists four baseline-derived metrics it cannot independently verify for this older archive: target and non-target bone rotation RMS, opposite-hand control deviation, and opposite-hand bone cross-talk. A future schema-v2 capture can cover those metrics. This report is an offline recomputation of the existing archive, not a new Unity run.

## Remaining A6 work

This slice does not establish the 26-joint tracking-to-20-control mapping, IK fingertip residuals, optical input, true source-to-bone latency, or the rest of the A6 quality metrics. The metric's Unity-unit values are not physical distances until the rig scale is independently validated. Production was not merged or changed.
