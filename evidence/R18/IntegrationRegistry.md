# R18 Virtual-Hand Integration Registry

This registry is the project-management source of truth for the combined Unity
virtual-hand code. The machine-readable companion is
`evidence/R18/IntegrationRegistry.json`.

## Authoritative line

| Role | Reference |
| --- | --- |
| Review branch | `codex/virtual-hand-cycle01-r18-integration` |
| Review head at this audit | `6563fd39a327e8caa61a5911134ad81a7b185de4` |
| Immutable comparison base | `codex/virtual-hand-cycle01-r17-integration @ fc52eed` |
| GitHub review | PR #1, R18 integration into the R17 integration baseline |
| Production `main` | unchanged at `a73a3a6` |

New virtual-hand integration work starts from the R18 review branch. Original
task branches remain evidence and rework sources. They are not alternative
production owners.

## Integrated once

- R17 geometry, palm translation/rotation and skeleton export are already in
  the base. Differing source commit hashes do not imply missing functionality.
- The published R16 capability tail is an ancestor of R18.
- Astra R18 contact-grasp patches have zero unique patches versus R18.
- Accepted H09-101, H10-101, H10-103 and H11-101 commits are ancestors of R18.
- Shared target authoring, accepted palm observation and single-drain contact
  diagnostics are the consolidated implementations. Older builders and task
  branches do not get copied back into the review line.

## Held accepted sources

Accepted means the isolated task met its own acceptance tests. It does not make
the branch a second production owner.

| Task | Disposition | Integration reason |
| --- | --- | --- |
| GLM-H06-020 | `HELD_OVERLAP` | Its single-frame wrist/arm validator overlaps `WristArmInvariantHarness` and `ArmReachGeometry`, which already cover the real solver/aligner path. |
| GLM-H02-106 | `HELD_ISOLATED` | The task forbids push/merge and needs a single-owner design around `JointCommandComposer` before admission. |
| GLM-H07-101 | `HELD_ISOLATED` | The task forbids push/merge and would introduce another filter beside `TrackingStabilityFilter`. |
| GLM-H07-102 | `HELD_ISOLATED` | The task forbids push/merge and overlaps router/Host epoch and recovery ownership. |
| GLM-H08-021 | `HELD_ISOLATED` | The task forbids push/merge. Admit its adapter only through the canonical Host/FSM route, without copying its large evidence history. |
| GLM-H08-102 | `HELD_ISOLATED` | The task forbids push/merge and its supervisor may not become another contact state owner. |
| GLM-H15-101 | `HELD_DEPENDENCY` | It depends on the excluded H15-020 arbiter and its own task also forbids push/merge. |

## Excluded until state changes

- GLM-H01-104, H10-102, H12-101 and H12-102 remain `REWORK`.
- GLM-H15-020 remains isolated under its explicit no-push/no-merge contract.
- GLM-H08-022 and H16-102 are `READY`, not completed integration inputs.
- Superseded task branches and branch aliases that share the same head are not
  merged twice.

## Local worktree policy

The Unity repository currently has 80 registered worktrees. Seventy-four are
clean. Six contain tracked or untracked work and are explicitly protected in
the JSON registry. Do not prune, delete or repurpose those worktrees.

Keep these active entry points:

1. the canonical `codex/virtual-hand` checkout
2. the read-only R17 comparison worktree
3. the Astra R18 source-delivery worktree
4. the R18 integration worktree

Clean historical worktrees may be detached from the worktree list only after
confirming that no Unity process is using them. Retain their branches and
remote evidence. The separate BCI-Game research repository is managed in a
different ledger.

## Verification

Run from PowerShell after fetching remote refs:

```powershell
./Tools/verify_virtual_hand_integration.ps1
```

The check confirms required ancestors, patch-equivalent Astra sources and that
excluded task commits have not entered the review history. It is read-only.
