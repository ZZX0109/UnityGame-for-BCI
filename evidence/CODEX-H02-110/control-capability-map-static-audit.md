# CODEX-H02-110 static capability map audit

Baseline: a0fb6473cadd44de2255b57c502783893540dea2.

The machine-readable map records 20 controls, 69 native profile bones, 21 bindings, quaternion-derived local deltas, left/right prefab profile identity, and the runtime formula for MCP spread axes.

Findings: thumb control 1 couples thumb_01 and thumb_02; thumb opposition is endpoint alignment rather than a fixed anatomical axis; palm closure follows the mean of four MCP channels; serialized ControlBinding.influence is not consumed by the native driver path. Spread axes are recomputed from instantiated landmarks, so this report does not claim numeric spread axes or measured bilateral parity.

Unity EditMode/PlayMode tests, XML reports, and runtime scene readback were not run; formal scheduling remains SAFE_STOP. This is a static candidate artifact, not task acceptance.
