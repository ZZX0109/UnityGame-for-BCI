# Current shared-core midline IK run

- Unity test: Neuralife.VirtualHand.PlayTests.UpperLimbR64RuntimeReachContinuityPlayModeTests.SavedPrefabsCrossBodyMidlineOnBothSidesWithStableElbowBranchAndLengths
- Result: **Passed**, 1 passed / 1 total.
- Tested branch and code revision: codex/upper-limb-shared-core-r1-20261208 at d75f0bcfa4f8afa8773b6b9143e04a4b74718883.
- Environment: Unity 2022.3.62f3c1, Direct3D11.
- Fixture: saved Game03 FirstPersonFullBody.prefab and Elena FirstPersonHands.prefab. This is software simulation only; no patient or live-device data.
- The legacy test source writes under evidence/R85 even though its test class is named R64. These files were copied from that run. The JSON's baselineCommit value is the source's hard-coded legacy constant a81d91da6f3ee6b8f5246f19b437a3178a0f04cd; it is not the tested worktree revision. The tested revision is the Git SHA above.

## Runtime result

| Side | Crossed | Crossings | Elbow branch switches | Max position residual | Max orientation residual | Final position residual | Final orientation residual | Upper arm length drift | Forearm length drift | Opposite wrist drift |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Left | True | 1 | 0 | 0.00999872945249081 m | 3.98839211463928 deg | 0.00496118050068617 m | 2.97296833992004 deg | 1.78813934326172E-07 m | 1.34110450744629E-07 m | 0 m |
| Right | True | 1 | 0 | 0.00999740418046713 m | 3.98013949394226 deg | 0.00497046764940023 m | 2.96505904197693 deg | 1.34110450744629E-07 m | 1.19209289550781E-07 m | 0 m |

The configured tolerances are 0.00999999977648258 m and 4 degrees. This commit records verification evidence only; it does not change the runtime implementation.

## SHA-256

- evidence\B8\shared-core-r1\r64-current-midline-runtime.json — 5e183615674e538e957409b1abf15d7d7acf81727e33108676509f4baef57de2
- evidence\B8\shared-core-r1\r64-current-left-cross-midline.png — 0f4b23ce411cdbf1a9b1cf03b43a1e78f65d77140e883dbbee5460905e9c661a
- evidence\B8\shared-core-r1\r64-current-bilateral-cross-midline.png — cf99a6dae51837a74858ff5571c8e53ff3627eed38e30469a89522be12b6823c