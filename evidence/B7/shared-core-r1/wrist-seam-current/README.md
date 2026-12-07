# Wrist/palm seam — current shared runtime capture

The diagnostic and overlay-authority captures use the Game03 shared-core worktree based on commit `6767c8073c52924377ea8bb295944c629e7d46a6`, Unity 2022.3.62f3c1 and Direct3D11.

- `wrist-seam-both-layers-diagnostic-playmode.xml` and `wrist-seam-runtime-fixture-both-layers.json` accompany the initial diagnostic image `visuals/fixture-both-hand-layers.png`. That image intentionally renders both hand layers and is not the first-person production composition. `visuals/embedded-hands-only-initial-diagnostic.png` shows the embedded layer by itself from that run.
- `wrist-seam-overlay-authority-playmode.xml` is the rerun after updating the seam test. It passed 1/1. The new assertions check that the embedded body hand renderers are hidden while overlay hand renderers remain visible in the full-composition image.
- `visuals/full-composition-overlay-authority-prepared.png` shows the overlay as the sole visible hand authority. `visuals/embedded-body-hands-only-prepared.png` shows the embedded body hands by themselves on the updated run.

The wrist markers and overlay wrist landmarks have near-zero position residual in this static ±30° forearm-pronation capture. The reported 0° rotational drift is relative to each layer's own neutral local offset; the large offsets are neutral rig offsets. This verifies stability of measured points, not full orientation equivalence, dynamic reacquisition or physical tracking performance.

The 0.02 m and 0.1° thresholds are software references only. These runs are software-only and contain no patient or physical-device data. The JSON retains a legacy baseline commit field; use this note and the adjacent XML files for run context.
