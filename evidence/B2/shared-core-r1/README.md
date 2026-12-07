# B2 anatomical-frame verification on shared-core revision

Tested source revision: `f256e0f5821845b472f9326868d3d972e42e15e4` (`codex/upper-limb-shared-core-r1-20261208`). Unity 2022.3.62f3c1, Direct3D11.

## Results

- `UpperLimbAnatomicalFrameBuilderTests`: EditMode passed 18/18.
- `UpperLimbAnatomicalWristTargetPlayModeTests`: PlayMode passed 4/4 using the saved `FirstPersonFullBody.prefab` and the existing shared bone writer.
- Runtime metrics and screenshots in this folder were copied from that exact PlayMode run. Both sides moved independently; the opposite side's measured drift was zero in the synthetic fixtures. Segment lengths stayed at the saved avatar rig values (~0.2460 m upper arm and ~0.2424 m forearm). These are avatar dimensions, not human measurements.
- Inputs are synthetic software fixtures with `KinematicInference` provenance. No physical sensor or patient data was used.

## Frame review

The builder uses the pelvis-origin metre convention `+X wearer-right, +Y up, +Z forward`, converts sourced points into that frame, mirrors left-side landmarks through the sagittal plane, and preserves handedness for the ISB segment frames. It builds thorax, clavicle, scapula, two humerus options, forearm and a simplified third-metacarpal hand frame. Its axis construction matches the named landmark definitions in the ISB Part II paper; the second humerus option remains pose-dependent and serves the elbow reference, while the stable first option tracks upper-arm motion.

The current mapper uses thorax/humerus/forearm/hand frames. It does not map scapula motion into a scapula bone; the saved avatar has no scapula-named transform. Clavicle articulation exists on the saved avatar but the landmark mapper does not independently estimate clavicle channels from the current two-point SC–AC frame. The simplified wrist frame is not radius/carpal motion. Those remain explicit model/sensing limits.

Primary frame reference: Wu et al. (2005), *ISB recommendation ... Part II: shoulder, elbow, wrist and hand*, DOI 10.1016/j.jbiomech.2004.05.042, [ISB-hosted paper](https://isbweb.org/images/documents/standards/Wu%20et%20al%20J%20Biomech%2038%20%282005%29%20981%E2%80%93992.pdf).
