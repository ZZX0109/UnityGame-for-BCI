# B4 continuity/recovery validation on shared-core revision

Tested source revision: `42cdc8bbaef55a411f567e26c03c1838525c38e5` (`codex/upper-limb-shared-core-r1-20261208`). Unity 2022.3.62f3c1, Direct3D11.

## Results

- R63 tracking-validity/recovery PlayMode: passed 1/1. A disabled target was rejected; the arm held with 0 m drift and the opposite wrist also drifted 0 m. Reacquisition moved the wrist 14.0 mm on the first step across a 77.6 mm gap, then converged in 4 frames (66.7 ms) to 7.45 mm and 1.04° residual, within this test's 10 mm and 4° software limits.
- R64 cross-midline and near-extension PlayMode: passed 2/2 on the saved full-body and Elena hand prefabs. Both wrists crossed the body midline once; elbow-pole branch switches were 0; opposite-wrist drift was 0 m. Final cross-midline residuals were 4.96/4.97 mm and 2.97/2.97°. Maximum segment-length drift stayed below 1.8e-7 m. The near-extension run stayed finite with no pole-branch switches; maximum position residuals were 9.84/9.85 mm, below the test's 10 mm tolerance.

These are software fixtures. They verify target rejection/recovery and runtime IK continuity on actual saved avatar bones, but do not represent physical tracking or patient performance. The JSON files retain legacy baseline-commit constants; the tested source revision is recorded above.
