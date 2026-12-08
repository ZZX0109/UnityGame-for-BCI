# Control-to-bone response matrix audit

This offline tool reads the existing AnatomicalHandMotionTrace exports and summarizes actual bone Transform readbacks for one routed control stimulus. It does not add an input path, write to bones, launch Unity, or judge anatomical independence.

## Method

- Each trial is identified by its recorded target side and control channel.
- The stimulus window starts at the first routed frame where the target channel differs from the trace-start applied-control vector. Later routed frames are compared against the per-side trace-start bone baseline.
- Each response cell reports the peak geodesic local-rotation change in degrees and peak bone-origin displacement in Unity units in that side's current wrist-local frame. Values are also divided by the peak normalized control excursion for scale comparison.
- Other-channel changes are measured over the same window. A unilateral trace is marked isolated only when the target channel changes, the maximum deviation in all other target-side channels stays within the numerical isolation tolerance (default 0.0001 normalized units), and the opposite side keeps its baseline routed source, epoch, revision, and applied controls.
- Schema-v2 explicit route, control, rotation, and position baselines are required for explicit-baseline coverage. Schema-v1 or partial-baseline traces remain visible as legacy diagnostics and do not count toward explicit coverage.
- Coverage reports identify which of the 40 side/channel combinations have traces. Coverage is not an independence pass: expected biomechanical coupling and acceptance thresholds still require review.

## Recompute

From the repository root, run:

    python evidence/Neuralife/control-response-matrix-audit-20261208/analyze_control_bone_response_matrix.py evidence/Neuralife/A6-non-target-position-20261208/motion-trace.json.gz --output-dir evidence/Neuralife/control-response-matrix-audit-20261208

For a future capture set, pass all authorized trace archives or a directory containing them. The analyzer emits:

- control-bone-response-matrix.json: trial summaries, aggregated response cells, and coverage.
- control-bone-response-matrix.csv: per-side/channel/bone medians for explicit-baseline isolated trials, with legacy diagnostic medians kept separate.
- control-bone-response-trials.csv: per-trace bone responses and provenance.
- control-channel-coverage.csv: one row for each of the 40 expected side/channel trials.

The focused offline tests can be run with:

    python -m unittest discover -s evidence/Neuralife/control-response-matrix-audit-20261208 -p "test_*.py" -v

## Existing evidence result

The only available runtime trace is the schema-v1 822-frame software-scene trial for Left channel 0. It contains 69 actual Elena bone transforms per side. The analyzer reads 820 routed response frames after the control changes, observes a peak normalized input excursion of 0.9744421, and finds no deviation in the other 19 applied controls. The directly bound thumb-base local rotation changes by 10.04217 degrees; the maximum opposite-side local rotation excursion is approximately 0.0000024 degrees. The largest wrist-local bone-origin displacement on the target side is 0.0191173 Unity units.

Because the archive has no schema-v2 explicit rotation and control baselines, Left channel 0 is classified as legacy diagnostic evidence. Explicit-baseline isolated coverage is 0 of 40 side/channel combinations; 39 combinations have no trace. No Unity test, build, scene, XML, profiler run, or new experiment was performed under SAFE_STOP.
