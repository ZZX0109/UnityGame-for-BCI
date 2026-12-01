# R14-ASTRA-01 verification

- Unity: `2022.3.62f3c1`, batch mode, no third-party installation.
- Scene builder: passed; generated the experiment scene, reusable target prefab,
  and deterministic NDJSON from the actual Elena prefab.
- Targeted EditMode tests: 9/9 passed. The tests cover all analytic shapes,
  non-unit-scale rejection, ten real Elena tip transforms, two palm references,
  scene opening, component counts, SI palm-local values, and NDJSON fields.
- Integrated GLM GraspLab geometry tests: 20/20 passed, including the latest
  object/world point-normal and inverse-transpose non-uniform-scale cases.
- Export: 40 records (4 targets x 2 hands x 5 fingers), 14 valid and 26
  explicitly invalid/distant records. Invalid records are retained rather than
  silently promoted to valid contacts.
- Export SHA-256:
  `e72e573951b80fcbee5fa3fe6fc8f6ec7c3eed733bb20edb306c8db399fe383f`.
- Maximum exported palm-local magnitude: `0.20755703345424645 m`.
- Provenance: `synthetic_scene_asset_readback`; this is not human, device,
  clinical, force, or grasp-authority evidence.

The builder log and NUnit XML are stored beside this report. GLM's existing
GraspLab geometry and later normal-transform rework were integrated as commits,
not reimplemented in the Astra experiment directory.
