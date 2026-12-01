# R15 Astra GLM-H09-151 delivery

- Baseline: `codex/virtual-hand-cycle01-r15-joint-demo@8c053ab35a42084256a94043bf806e0ed0a7a2d9`
- Branch: `codex/astra-grasp-geometry-r15`
- Unity: `2022.3.62f3c1`
- Scene build: `GraspGeometryLabBuilder.BuildScene` completed and generated the
  scene, reusable prefab, and deterministic NDJSON.
- Targeted EditMode: 9/9 passed (`editmode.xml`).
- Export: 40 rows = four shapes x two actual Elena hands x five fingers;
  14 valid contacts and 26 explicit invalid samples.
- Recalculation: maximum world contact reconstruction error from exported
  row-major matrix and object-local position is `9.404807274515777e-09 m`.
- Normalization: maximum contact normal norm error is
  `5.755474230539903e-08`.
- Distance: all `surface_distance` values are non-negative and exactly equal
  to `abs(signed_distance)` within exported precision.
- Provenance: all rows use `source_type=REPLAY`; no device, human, force, or
  physical-grasp claim is made.

The final Unity scene-build and targeted test processes exited normally. The
build log contains the generated-asset success marker and the test runner
produced the passing XML result.
