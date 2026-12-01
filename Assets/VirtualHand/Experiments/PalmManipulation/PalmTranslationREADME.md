# Palm Translation Lab (GLM-H10-151)

Open `PalmTranslationLab.unity`. The scene uses both actual Elena hands and the
H09 reusable analytic targets for Sphere, Cube and Cylinder. The gold line is
the object world trajectory, the cyan line is its palm-relative trajectory,
RGB lines are the rigid palm axes, and the white line is current relative
displacement.

The export distinguishes palm world displacement, object world displacement
and object displacement relative to the palm. In particular, the synchronous
trajectory has world motion with approximately zero palm-relative
displacement, while `palm-moves-object-world-fixed` has zero object world
motion and non-zero palm-relative displacement.

Output: `PalmTranslationSamples.ndjson`, schema
`neuralife.palm-translation/1.0.0`, positions in metres, source `REPLAY`.
