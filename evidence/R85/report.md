# R85: current-branch reach and singularity revalidation

## Baseline and scope

- Runtime baseline under test: `a81d91da6f3ee6b8f5246f19b437a3178a0f04cd` on `codex/upper-limb-game03-r75-posture-matrix`.
- Unity `2022.3.62f3c1`; PlayMode **2/2 passed**, EditMode solver **1/1 passed**, saved-rig FK closure EditMode **1/1 passed**.
- Re-ran the existing R64 saved-prefab PlayMode coverage at the current runtime baseline. Only its evidence directory and recorded baseline SHA were redirected to R85; the R64 results remain unchanged.
- Tested `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab` (GUID `a48935113e7af7840b0d62fac438835e`) with `Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab` (GUID `aa867d323980c1349a248d1d48339d3f`). No runtime controller, prefab, or authored avatar asset was changed in this increment.
- Software simulation only. The configured engineering ROM and saved avatar measurements are not patient data, human anatomical measurements, or clinical limits.

## Full-extension approach and recovery

The test drives each saved arm through the elbow-flexion targets `8°, 4°, 2°, 1°, 0°, 1°, 2°, 4°, 8°`. At the 0° target, FK places the wrist at the sum of the measured avatar segment lengths (`0.488422 m`), exercising the model's maximum-reach boundary.

| Metric | Left | Right |
|---|---:|---:|
| 0° target settled | Yes | Yes |
| Runtime accepted elbow angle at boundary | 0.571° | 0.573° |
| Elbow-pole branch switches over approach, extension and recovery | 0 | 0 |
| Maximum actual elbow-point step in the singularity sequence | 1.578 mm | 1.580 mm |
| Maximum upper-arm / forearm length drift | 0.119 / 0.164 µm | 0.045 / 0.089 µm |
| Maximum wrist position residual during the sequence | 9.836 mm | 9.848 mm |
| Maximum wrist orientation residual during the sequence | 2.195° | 2.203° |
| Final wrist position / orientation residual | 1.838 mm / 0.296° | 1.837 mm / 0.309° |
| Opposite wrist drift | 0 m | 0 m |

The configured IK tolerances are 10 mm and 4°. “0° target” is the requested model boundary; the runtime's admitted angle remains about 0.57° because of its numerical/reach solution. These figures do not identify a human extension limit.

## Cross-body reach

Each arm was driven from approximately `±160 mm` body-space wrist X to a target approximately `∓37.3 mm`. The actual wrists crossed the body midline once per side and finished at `+35.4 mm` left and `−35.4 mm` right.

- Elbow-pole branch switches: `0` on each side.
- Maximum elbow-pole residual: left `0.976 mm`; right `0.973 mm`.
- Maximum elbow-point step: left `0.942 mm`; right `0.937 mm`.
- Maximum wrist position / orientation residual during movement: left `9.999 mm / 3.988°`; right `9.997 mm / 3.980°`.
- Final wrist position / orientation residual: left `4.961 mm / 2.973°`; right `4.970 mm / 2.965°`.
- Opposite wrist drift: `0 m` in both runs.
- Maximum upper-arm and forearm length drift: below `0.18 µm`.

## Bilateral FK closure EditMode

`SavedGame03RigClosesForwardKinematicsAcrossBilateralJointExcitations` measured all 20 requested combinations (both sides × ten joint channels), with no skipped sample. Maximum shoulder, elbow, and wrist position errors were `1.787e-7 m`, `1.422e-7 m`, and `3.211e-7 m`. Maximum upper-arm and forearm length errors were `1.192e-7 m` and `1.341e-7 m`. Maximum upper-arm, forearm, and wrist quaternion errors were `0°`; opposite-arm position and rotation drift were `0 m / 0°`.

## Evidence and visuals

- PlayMode XML: [`playmode-tests.xml`](playmode-tests.xml), **2 passed / 0 failed**.
- Seated-arm solver EditMode XML: [`editmode-tests.xml`](editmode-tests.xml), **1 passed / 0 failed**.
- Saved-rig FK closure EditMode XML: [`fk-closure-editmode-tests.xml`](fk-closure-editmode-tests.xml), **1 passed / 0 failed**.
- Full-extension / recovery samples: [`near-extension-runtime.json`](near-extension-runtime.json).
- Cross-body runtime samples: [`midline-runtime.json`](midline-runtime.json).
- Bilateral bone-position and orientation residuals: [`fk-rig-closure-editmode.json`](fk-rig-closure-editmode.json).
- Runtime screenshots: [left cross-body](visuals/left-cross-midline.png) and [bilateral cross-body](visuals/bilateral-cross-midline.png). Both are renders of the saved prefab during PlayMode, not offline illustrations.

## SHA-256

| File | SHA-256 |
|---|---|
| `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab` | `C891D5049174726D9404972FAEC8E3F7FA11DE485AC72BE5C3C196ACF51507DC` |
| `Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab` | `52A339AD6D84186FDE728AB7D48C05848110716C4375BA7A10E444C9AE3A9905` |
| `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/UpperLimbKinematics.cs` | `8A3B4E31CC0D92D7175CC35AA2E6F82C46651DFCFF195C9F520BE0DA700227AB` |
| `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/BilateralUpperLimbController.cs` | `2CAEA3234973AD342BE5F78CC72FFDE84D3D816A661C0911D2AFFE5CCD88C3F9` |
| `Assets/VirtualHand/Scripts/Runtime/Body/FullBodyPoseController.UpperLimb.cs` | `EA66803FAAA24137787F1FEBCC2E66A76F01A20EC0FF8DC2FA1E9CB262A1AB4D` |
| `Assets/VirtualHand/Scripts/Runtime/Body/FullBodyPoseController.cs` | `A248C8EF59F9AEC3227AA9B5FBBA0FA11FDFE21C320C56BA218C627515897537` |
| `Assets/VirtualHand/Scripts/Runtime/SeatedArmSolver.cs` | `48EA56E5586B066022FD4F22AE41667E3164CACD07418D19249EE7D77DBCC8A5` |
| `Assets/VirtualHand/Tests/PlayMode/UpperLimbR64RuntimeReachContinuityPlayModeTests.cs` | `7F1CA5399B4AB5AEF377090FF7A0CC8F2707CB08074E2FA373AEC00168120D34` |
| `Assets/VirtualHand/Tests/Editor/UpperLimbR71KinematicClosureEditModeTests.cs` | `82144C31028BAC5D287BF68B519F5D0D1525B292836586F4B1B230545F2C9CB6` |
| `Assets/VirtualHand/Tests/Editor/SeatedArmSolverTests.cs` | `D706BF8B6636A7E32C8D31444B40F4E24C20D49A7E5FDE6DABD2834E043F36F5` |
| `Assets/VirtualHand/Tests/Editor/SeatedArmSolverEditModeChecks.cs` | `388CE4405C5CBCBB2203195AEE880CCE94436636BF0C98A7E487390B6A39495A` |
| `evidence/R85/playmode-tests.xml` | `B9F377767CD6DE0EB7D9C1446C46B65AAB2BE1FD666B10CDDB2AA9EBE93636F4` |
| `evidence/R85/editmode-tests.xml` | `21B47ECC52199481BFBC2E6914EE255B7B532B62021503BAC3FC61B72305123B` |
| `evidence/R85/fk-closure-editmode-tests.xml` | `69ADDFB6229B45CDFEDA8F3B4CFDB76962DE9C9B9054EDF550F217E57817C955` |
| `evidence/R85/near-extension-runtime.json` | `766EACF1306B1C5C9626E775748A0A1B41A803FDFE5959419AF226531719F88E` |
| `evidence/R85/midline-runtime.json` | `5E183615674E538E957409B1ABF15D7D7ACF81727E33108676509F4BAEF57DE2` |
| `evidence/R85/fk-rig-closure-editmode.json` | `06970EAE98DD20C4C85C8BEA41E09F8CBDDB19D453B1A7F2569253C68ED4A344` |
| `evidence/R85/visuals/left-cross-midline.png` | `AA397DB00DE49AA32E1CF167D3AEBA90691936D7E7621C764F3A338378DD40AE` |
| `evidence/R85/visuals/bilateral-cross-midline.png` | `CF99A6DAE51837A74858FF5571C8E53FF3627EED38E30469A89522BE12B6823C` |

## Remaining scope

This is current-branch software evidence for the saved Game03 avatar and existing hand route. It does not validate live optical/controller input, tracking-loss recovery, independently measured anatomical axes, other body sizes, or clinical outcomes. The Game03/Game04 shared runtime and the remaining B2–B8 work remain open.
