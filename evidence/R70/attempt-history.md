# R70 iteration history

- The fresh worktree lacked Unity's `Library` package cache and could not fetch the project's already-locked PICO OpenXR Git commit while GitHub was unreachable. Reused the exact cached package directory from R69 (`3aa3e62bff41df618529eeb60ff02c29a515dafe`) in ignored `Library/PackageCache`; `Packages/manifest.json` and `packages-lock.json` were unchanged.
- An early Unity invocation included `-quit`, exited after compilation without a test XML, and is not an acceptance run. The successful invocation omitted `-quit`.
- The first PlayMode pass verified install/idempotence, invalid-rig refusal, and independent arm movement but its camera screenshot had no visible hands because the test had not published hand controls. Added bilateral controls through the existing `UpperLimbHandPoseProvider`, asserted both router selections, zero wrist-hand residuals, and visible overlay renderers.
- The strengthened test's first compile caught two test-only mistakes (`FirstPersonWrist.position`); corrected both to `FirstPersonWrist.transform.position`. No runtime source defect was found.
- Final targeted PlayMode run passed 1/1 and captured `visuals/reusable-runtime-player-camera-routed-hands.png`. The initial no-hands capture and intermediate Unity logs remain local/untracked as iteration evidence; they are not cited as final acceptance artifacts.
