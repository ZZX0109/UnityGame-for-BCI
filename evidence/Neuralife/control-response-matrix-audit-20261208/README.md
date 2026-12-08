# Control-to-bone response matrix audit

This offline tool reads the existing AnatomicalHandMotionTrace exports and summarizes actual bone Transform readbacks for one routed control stimulus. It does not add an input path, write to bones, launch Unity, or judge anatomical independence.

## Method

- Each trial is identified by its recorded target side and control channel.
- The stimulus window starts at the first routed frame where the target channel differs from the trace-start applied-control vector. Later routed frames are compared against the per-side trace-start bone baseline.
- Each response cell reports the peak geodesic local-rotation change in degrees and peak bone-origin displacement in Unity units in that side's current wrist-local frame. Values are also divided by the peak normalized control excursion for scale comparison.
- Other-channel changes are measured over the same window. A unilateral trace is marked isolated only when the target channel changes, the maximum deviation in all other target-side channels stays within the numerical isolation tolerance (default 0.0001 normalized units), and the opposite side keeps its baseline routed source, epoch, revision, and applied controls.
- Schema-v2 and schema-v3 explicit route, control, rotation, and position baselines are required for explicit-baseline coverage. For v3, expected target-chain position paths must be unique, valid members of the bone map and include the direct control binding. Invalid v3 target-chain metadata is excluded from explicit and legacy coverage. The analyzer independently recomputes the exported non-target position RMS and denominator from the trace baselines. Schema-v1 or partial-baseline traces remain visible as legacy diagnostics and do not count toward explicit coverage.
- Schema-v3 matrix rows label direct control bindings, expected target-chain motion, and other bones separately. This keeps expected descendant motion out of the non-target position metric without hiding its per-bone response.
- Coverage reports identify which of the 40 side/channel combinations have traces. Coverage is not an independence pass: expected biomechanical coupling and acceptance thresholds still require review.

## Recompute

From the repository root, run:

    python evidence/Neuralife/control-response-matrix-audit-20261208/analyze_control_bone_response_matrix.py evidence/Neuralife/A6-target-chain-exclusion-20261209/A6-target-chain-exclusion-motion-trace.json.gz --output-dir evidence/Neuralife/control-response-matrix-audit-20261209

For a future capture set, pass all authorized trace archives or a directory containing them. The analyzer emits:

- control-bone-response-matrix.json: trial summaries, aggregated response cells, and coverage.
- control-bone-response-matrix.csv: per-side/channel/bone medians for explicit-baseline isolated trials, with legacy diagnostic medians kept separate.
- control-bone-response-trials.csv: per-trace bone responses and provenance.
- control-channel-coverage.csv: one row for each of the 40 expected side/channel trials.

The focused offline tests can be run with:

    python -m unittest discover -s evidence/Neuralife/control-response-matrix-audit-20261208 -p "test_*.py" -v

## Existing evidence result

The earlier schema-v1 software-scene trial is retained as historical evidence. It contains 69 actual Elena bone transforms per side; its explicit-baseline coverage was 0 of 40 combinations, with 39 combinations missing. The dated 2026-12-09 schema-v3 recomputation and its narrower conclusion are documented in `evidence/Neuralife/control-response-matrix-audit-20261209/README.md`.

Because that archive has no schema-v2 or schema-v3 explicit rotation and control baselines, Left channel 0 is classified as legacy diagnostic evidence. No Unity test, build, scene, XML, profiler run, or new experiment was performed under SAFE_STOP.
