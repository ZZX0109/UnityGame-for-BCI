# B6 Game03 upper-limb task lab

- Tested source: `2bef8d7fb4b873df2d624ccbd0aaf74b43b7b629` on `codex/upper-limb-shared-core-r1-20261208`.
- Unity Editor: `2022.3.62f3c1`.
- Scene: `Assets/UpperLimbTaskLab/Scenes/UpperLimbTaskLab.unity`, loaded in PlayMode with the saved `StreetCrossingFullBodyBinding`, `FirstPersonFullBody` rig, single hand host/router, and shared bilateral controller.
- PlayMode result: `UpperLimbTaskLabPlayModeTests.InteractiveLabDrivesActualGame03RigAndRecordsUserInput`, **1 passed, 0 failed**.
- The test commands left and right independently, switches between seated and standing, exercises the existing hand channel and release path, and records a 203-line JSONL motion/event trace.
- Observed actual wrist-transform deltas: left-only `22.366 mm`, opposite-side drift `0 mm`; right-only `22.206 mm`, opposite-side drift `0.833 mm`.
- Both-arm screenshots use the existing `BothArmsForward` software pose with target markers aligned to the wrists. The side-profile image is a diagnostic camera view of the same PlayMode body.
- `first-person-environment.png` is a render from the task scene's first-person camera; it shows the environment and does not by itself demonstrate visible hands.

All inputs are software simulated. These artifacts do not establish live OpenXR/headset tracking, human-subject performance, patient outcomes, clinical ROM validity, or anatomical accuracy beyond the measured transforms and assertions in this specific test.
