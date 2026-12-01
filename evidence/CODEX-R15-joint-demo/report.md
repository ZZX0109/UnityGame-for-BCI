# CODEX R15 — Bimanual Joint Freedom Demo

## Outcome

R15 integrates the previously isolated `HandJointLab` into the published R14 baseline and turns it into a directly runnable Unity presentation scene. It reuses the accepted `HandRigDriver` mapping rather than introducing a second controller.

Scene: `Assets/VirtualHand/Scenes/Diagnostics/HandJointLab.unity`

## Delivered display

- Real Elena left and right prefabs, each using its own `HandRigDriver`.
- 20 normalized controls per hand, 40 controls total.
- Per-finger MCP/PIP/DIP flexion plus thumb opposition and finger spread controls.
- Rest, fist, pinch, point and keyboard-ready deterministic manual presets.
- Automatic mirrored sweep over all 15 flexion channels per hand.
- Selected bone path, observed local angle and coupled-mover count.
- Camera orbit, zoom and reset controls.
- Dedicated camera, dark presentation background, key light, fill light and ambient setup.
- Keyboard shortcuts `1`–`5` for presets, `S` for sweep and `R` for camera reset.

All inputs in this scene are labelled manual/synthetic. This scene does not claim optical tracking, force, patient or clinical validation.

## Audit fixes

- Every public hand-side entry rejects enum values other than Left/Right.
- Coupled movers are recorded as complete driver-relative bone paths, not ambiguous transform names.
- The test fixture now instantiates the real right-hand prefab instead of duplicating the left-hand prefab.
- The display preserves all 20 controls when any one slider changes, so flexion updates do not erase spread/opposition state.
- Scene construction is independently tested for two distinct hand drivers, camera, lighting, display and orbit wiring.

## Verification

Unity: `2022.3.62f3c1`, Direct3D 11.

| Check | Result |
|---|---:|
| `HandJointLabTests` | 11/11 PASS |
| `HandJointLabSceneBuilderTests` | 1/1 PASS |
| Complete EditMode | 416/416 PASS |
| Complete PlayMode | 81/81 PASS |

Commands use `Unity.exe -batchmode -force-d3d11 -projectPath <worktree> -runTests` with the corresponding platform/filter and an explicit XML result path.

## Visual run

The generated scene was opened in the Unity Editor and run in Play Mode. Both real hand prefabs were visible, both 20-channel panels rendered, bone-path/angle readback was visible, and manual input changed the displayed hands. The visual run was performed after the scene-wiring test and before the complete regression.
