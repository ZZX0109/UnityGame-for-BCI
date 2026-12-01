# R15 Astra Grasp Geometry Lab

This scene is an offline, synthetic Unity experiment built from the real
`FirstPersonHands.prefab` Elena left/right assets.

Open `GraspGeometryLab.unity`. The scene contains:

- the unmodified Elena left and right hand prefab instance;
- sphere, box, cylinder, and finite-plane target instances based on one
  reusable `GraspGeometryTarget.prefab` using one analytic implementation for
  sphere, box, cylinder, and finite plane;
- visible contact-point spheres and normal cylinders;
- `GeometryDataExport`, whose component context menu **Export Deterministic
  Grasp Geometry** rewrites `GraspGeometrySamples.ndjson`.

The exporter reads current Elena skin vertices through
`SkinnedMeshRenderer.BakeMesh`. A vertex is assigned to a finger only from its
dominant imported distal-bone skin weight. The palm frame is the actual native
`hand.R_02` transform. It does not infer geometry from the 20 control values.

All length values are metres. `contact_position` is Unity world space;
`object_local_position` and `object_local_normal` are in the target root;
`palm_local_position` uses the relevant Elena palm origin and orientation,
with inherited FBX scale deliberately excluded so the value remains metres. Invalid or
distant samples remain in the file with `validity=false` and an explicit
`invalid_reason`.

`surface_distance` is always non-negative. `signed_distance` is negative
inside a closed surface and positive outside. Every row also exports
`shape_type`, `geometry_version`, canonical `target_dimensions`, target local
pose, and a row-major `target_local_to_world` matrix. Together with
`hand_surface_position`, these fields independently reproduce the analytic
projection, contact point, normal, and distance.

The output uses `source_type=REPLAY` and provenance
`synthetic_scene_asset_readback`. It is not DEVICE,
human, clinical, force, or grasp-authority evidence. The experiment never
emits `FingerContactEvent`, never calls `BimanualGraspCoordinator`, and never
writes a `Rigidbody` or `HandRigDriver`.

To regenerate the scene from source, run the Unity editor menu:

`Neuralife > Virtual Hand > Build R15 Grasp Geometry Lab`
