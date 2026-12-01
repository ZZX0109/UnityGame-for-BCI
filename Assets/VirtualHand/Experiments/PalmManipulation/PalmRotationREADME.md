# Palm Rotation Lab (GLM-H10-152)

Open `PalmRotationLab.unity`. The scene uses both actual Elena hands, a Sphere
and a Cylinder. The cylinder has an off-axis asymmetric marker; its marker pose
is exported separately so axial-spin observability is not inferred from the
symmetric cylinder surface.

`relative_quaternion_xyzw` records the Unity Transform pose relative to the
palm. `delta_quaternion_xyzw` is exactly
`inverse(q_relative_initial) * q_relative_current`. The separately exported
`palm_frame_delta_quaternion_xyzw` defines `rotation_axis_palm_unit`.
Geodesic comparison uses `abs(dot(q1,q2))` equivalence, implemented with a
numerically stable relative-quaternion `atan2` calculation.

Output: `PalmRotationSamples.ndjson`, schema
`neuralife.palm-rotation/1.0.0`, angles in radians, source `REPLAY`.
