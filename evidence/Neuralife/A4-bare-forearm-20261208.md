# A4 裸露腕部和前臂

- Branch: `codex/neuralife-a4-h05-ik-integration-20261208`
- Parent HEAD: `fa9d9a51bb16c569e7dd1faeb62a4e6e57099655`
- Implementation commit: `9a994360` (`Use bare skin forearms in first-person hands`)
- Production branch: unchanged

## Actual changes

- `FirstPersonHandPrefabBuilder` now creates a persistent forearm mesh from the existing Elena skin rig and skin material. It samples the authored wrist cross-section, extends 0.24 m toward the elbow, and overlaps the hand mesh by 0.002 m.
- `FirstPersonBareForearmVisual` provides the shared mesh creation path. `FirstPersonWrist.Awake` uses it for older serialized hand prefabs, hides the legacy woven wrist cuff, and keeps the generated runtime mesh as a child of the existing visual root. The control and bone-writing path is unchanged.
- `ContinuousArmSleeve` and its fixture/tests are renamed to `ContinuousBareArmVisual`. The existing shoulder/elbow/wrist mesh uses the Elena skin material and an interior skin-texture patch rather than a cloth material.
- Both serialized `Woven wrist cuff` objects in `FirstPersonHands.prefab` are inactive. The editor builder creates the replacement bare forearm on the next prefab build.
- `FirstPersonPrefabTests` now includes a bilateral regression case for generated skin forearms and disabled legacy cuffs.

## Verification and limits

- `git diff --cached --check`: passed before commit.
- Unity compilation, prefab rebuild, EditMode/PlayMode tests, scene preview, screenshots, and XML: not run or produced. The formal scheduler remains `SAFE_STOP`.
- The serialized prefab still contains the inactive legacy cuff objects and references their old mesh/material assets. The runtime fallback and new editor-generated mesh have not been visually verified. Skin UV placement, wrist seam, mirrored-side appearance, and runtime material/style coverage remain unverified.
- The new test is a targeted check for this change and should run after the SAFE_STOP gate is lifted; no other tests need repeating unless their inputs change.
