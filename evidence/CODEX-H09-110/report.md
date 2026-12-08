# CODEX-H09-110 — geometric grasp gate

## Delivery

- Worktree branch: `agent/codex-h09-110-policy-integration`
- Frozen baseline: `27bd2433afd9c4fcc7141f44984202db266a1b39`
- Local implementation commit: `d3b0c4e8`
- Remote check: `agent/codex-h09-110-policy-integration` and `agent/glm-h09-110-geometric-policy` both remained at the frozen baseline when checked. This commit was not pushed or merged.

## Changes

- Added an opt-in geometric candidate gate to the existing `BimanualGraspCoordinator`; the default constructor path keeps legacy decisions.
- Cached the latest Down/Held geometry for each active per-hand finger episode, and cleared it on Up, Cancel, object switch, and `ResetHand`.
- Rejected geometry candidates before ownership or handover-pending state can be created. Typed refusal details are exposed through `GeometricCandidateRefused`.
- Added `CandidateMode` to existing transitions while preserving the established `GraspMode` and transition enums used by downstream mappers and physics execution.
- Added EditMode coverage for legacy compatibility, opposed pinch acceptance, same-direction/Unknown refusal, hand/object/episode isolation, handover completion, and receiver loss. Added a PlayMode negative integration test that checks no mapper binding, physical binding, or joint follows a rejected candidate.

## Verification

- `git diff --check`: passed before commit.
- Whitespace scan of new test and metadata files: clean.
- Unity EditMode and PlayMode tests: **not run**. The H09 task specification says the current management turn does not run Unity tests. No XML, Unity log, or screenshot is claimed.
- Unity compilation was not run, so the added C# tests remain unverified by the Unity compiler in this round.

## Boundaries

- No Host, Router, Driver, contact-event contract, mapper, or physical executor implementation was changed.
- No formal experiment, device session, human evaluation, push, merge, or production-branch update was performed.
- Source epoch is still represented by the existing caller contract: callers must invoke `ResetHand` on epoch change. `FingerContactEvent` itself carries no epoch field, so this task does not claim independent stale-epoch detection.
- This task changes grasp policy only; it does not change avatar appearance. The separate A4 bare-forearm work remains the appearance implementation, and its targeted Unity test previously could not start because the Unity LicensingClient reported an unavailable access token.
