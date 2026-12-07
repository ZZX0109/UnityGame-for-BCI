# B3 FK/IK closure on shared-core revision

Tested source revision: `386e4143151e4155c85ed7377505c43163bad11d` (`codex/upper-limb-shared-core-r1-20261208`). Unity 2022.3.62f3c1, Direct3D11.

## Results

- EditMode closure test passed 1/1 and measured 20/20 bilateral joint-channel samples on the saved Game03 body prefab. Maximum position closure error was 0.000000321 m at the wrist; upper-arm and forearm length errors were at most 0.000000119 m and 0.000000134 m. Maximum quaternion errors and opposite-arm drift were 0° and 0 m.
- PlayMode closure test passed 1/1 in `StreetCrossingScene` with 120 samples per side. The left and right wrists moved 0.461 m and 0.495 m. Opposite-side drift was 0 m for left-only motion and 0.047 mm for right-only motion. Maximum shoulder, elbow, and wrist position residuals were 0.000000030 m, 0.000000858 m, and 0.000000787 m; segment-length errors were below 0.0000011 m; quaternion residuals were 0°.
- Both tests drive the saved rig's actual shoulder/upper-arm/elbow/lower-arm/wrist transforms. Input is software-simulated, as marked in the PlayMode JSON. This verifies numerical closure and routing; it does not measure human motion, device accuracy, or clinical performance.

`runtime-closure-scene.png` is the current PlayMode capture. `fk-rig-closure-editmode.json` and `runtime-closure-playmode.json` contain the full samples and residuals. Their legacy `baselineCommit` fields do not identify the current source revision; use this README and the adjacent test XML files.
