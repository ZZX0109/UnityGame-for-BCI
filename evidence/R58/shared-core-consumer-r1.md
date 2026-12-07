# Game04 R58: shared upper-limb core consumer integration

- Branch: `codex/upper-limb-game04-shared-core-r1-20261208`
- Base: `08d0671a501b4901a88250905bb5eced9299e75b`
- Package source: `com.neuralife.upper-limb-core` at `434b8f6ee7eb8cae3082c18e46334cc056ea43b5`
- Scope: replace Game04's duplicate shared solver sources with the shared UPM package; keep Game04 adapters/controllers in `Assets`.

## Changes

- Pinned the Git UPM dependency and lock entry to the exact shared-core commit.
- Removed the local copies of `SeatedArmSolver`, `UpperLimbKinematics`, `UpperLimbAnatomicalFrames`, `UpperLimbAnatomicalJointMapper`, and `UpperLimbCollisionEvaluator`.
- Moved `SeatedHandSide` ownership to the package while preserving its namespace and enum values.
- Added `Neuralife.UpperLimb.Core` references to the six direct consumers: runtime, editor, EditMode tests, PlayMode tests, ContactGrasp, and PhysicalGrasp.

## Static checks

- JSON parsing passed for the package manifest, lock file, and all six edited assembly definitions.
- `git diff --check` and `git diff --cached --check` passed.
- Source comparison against the pinned package commit found byte-identical R58 copies for the four `UpperLimb*` implementation files. `SeatedArmSolver` differs only in an XML documentation comment on the reach tolerance constant.
- GUID audit: the package retains matching Game04 `.meta` GUIDs for `SeatedArmSolver`, `UpperLimbKinematics`, and `UpperLimbCollisionEvaluator`. `UpperLimbAnatomicalFrames` and `UpperLimbAnatomicalJointMapper` have different package GUIDs from their former Game04 copies; their declarations are data types and static utility types, not `MonoBehaviour` components.

## Unity validation status

Unity package import was attempted but did not complete. Unity's Git UPM resolution failed to connect to `github.com:443`; the log also contains an access-token update warning, followed by successful entitlement resolution. No Game04 compilation or test result is claimed. Retry import and run the Game04 suites in an environment where Unity's package-manager Git process can fetch the pinned GitHub dependency.
