# Schema-v3 control-to-bone response audit

This report reanalyzes the existing A6 target-chain-exclusion trace with the offline response-matrix analyzer. It adds no runtime control path and writes no bones.

## Input and provenance

- Archive: `A6-target-chain-exclusion-motion-trace.json.gz`
- Trace schema: `neuralife.anatomical-hand.motion-trace.v3`
- Trial: Left side, control channel 0, 978 frames, 69 mapped Elena bones per side
- Archive SHA-256: `9730db7f83c8b2f33831c2453d8d1095e53dfdf783c6831acabceea6f91c172e`
- Uncompressed JSON SHA-256: `bbc7a0511b8a4cfcd0b983e25c395cd5a3a260671353b7015495e792a52e3325`
- Base analyzer revision: `859d1a9a6c07b66ab9d2c4997e153f38565b7608`

## Results

- The trial has an explicit schema-v3 baseline and an isolated single-channel stimulus. It contains 976 routed response frames, a peak normalized target excursion of `0.9742222428321838`, and maximum off-target control leak `0`.
- The directly bound thumb-base bone reaches `10.0399073352°` local rotation. Its wrist-local origin displacement is `0 Unity units`.
- Ten expected target-chain descendants are labeled separately from direct bindings and other bones. Their largest observed wrist-local origin displacement is `0.0191129755 Unity units`.
- The opposite hand's maximum observed local rotation change is `0.00000241484°`; its maximum wrist-local origin displacement is `0 Unity units` for this trace.
- The analyzer independently recomputed the v3 non-target position metric on all 978 frames. All 11 expected-motion paths were excluded, the maximum valid denominator was 58 bones, and exported denominators and RMS values matched on every frame. Maximum absolute RMS error was `0 Unity units`.
- Coverage is 1 of 40 side/channel combinations: Left channel 0 is explicit-baseline isolated; the other 39 combinations have no trace. This is coverage evidence for one stimulus, not proof of behavioral independence or clinical performance.

## Files

- `control-bone-response-matrix.json`: trial provenance, recomputation status, coverage, and aggregated responses.
- `control-bone-response-matrix.csv`: aggregated per-bone matrix.
- `control-bone-response-trials.csv`: per-trace per-bone measurements and recomputation status.
- `control-channel-coverage.csv`: all 40 left/right channel combinations.

## Verification

Focused offline tests:

    python -m unittest discover -s evidence/Neuralife/control-response-matrix-audit-20261208 -p "test_*.py" -v

Result: 6 tests passed. Coverage includes schema-v2 compatibility, target/off-target and opposite-route isolation, verified schema-v3 recomputation, invalid expected-path rejection, and detection of an exported-metric mismatch.

The analyzer was run with:

    python evidence/Neuralife/control-response-matrix-audit-20261208/analyze_control_bone_response_matrix.py evidence/Neuralife/A6-target-chain-exclusion-20261209/A6-target-chain-exclusion-motion-trace.json.gz --output-dir evidence/Neuralife/control-response-matrix-audit-20261209

The command exited 0 with one usable trace and no errors. No Unity test, build, scene, profiler run, or experiment was started; the formal scheduler remains `SAFE_STOP`.
