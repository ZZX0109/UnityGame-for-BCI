# H06-110 accepted SHA reconciliation

Checked: 2026-12-07 UTC

## Result

The accepted-record SHA `b454bd6` does not resolve to a commit on GitHub for `ZZX0109/UnityGame-for-BCI`. The local object database resolves it to `b454bd60ea0d13323f372c9654fc060ba555802b`, subject `GLM-H06-110 r5: UI draft separated from accepted cache; restore commits per side`, parent `445311935d74f4ecf9950ce04e9b9fc608704b88`, tree `bb92b868b4faafc357395c7a5259d9fba37f3f8f`.

The connected GitHub API resolves branch `agent/glm-h06-110-bilateral-wrist` to [`a32dd4afdf7f5999c5ab4ad8cc5252ac1f86e3fe`](https://github.com/ZZX0109/UnityGame-for-BCI/commit/a32dd4afdf7f5999c5ab4ad8cc5252ac1f86e3fe), whose parent is the production baseline `a0fb6473cadd44de2255b57c502783893540dea2` and tree is `d07b8a68a2c37e21c89e427d6cbd1dca061c6e5b`.

The GitHub commit endpoint returned HTTP 422 (`No commit found for SHA: b454bd60ea0d13323f372c9654fc060ba555802b`). GitHub commit search returned no results for either `b454bd60` or its subject. The branch listing still points to `a32dd4a…`.

## Difference between the two local objects

The local graph shows `a32dd4a…` is an ancestor of `b454bd6…`; the reverse is false. There are four commits from `a32dd4a…` to `b454bd6…`:

- `26c21b8` — per-side wrist rotation controls, neutral reset, clear-wrist restore.
- `05bc2c7` — wrist reset/restore preserve finger channels.
- `4453119` — submit wrist commits cached wrist state only after Host acceptance.
- `b454bd6` — UI draft separated from accepted cache; restore commits per side.

The full diff changes 16 paths. It modifies `NeuralifeDemoController.cs` (144 insertions, 31 deletions) and `R20DemoIntegrationPlayModeTests.cs` (293 insertions, 12 deletions), and changes or removes 14 evidence paths. The commit trees are different.

## Audit status

`a32dd4a…` is the currently GitHub-readable branch head and is not the same tree as the accepted-record SHA. It must not be substituted for `b454bd6…` in acceptance reporting. The local `b454bd6…` acceptance record remains unverified against GitHub until that exact commit is published or an authoritative mapping is supplied. No remote branch was changed during this check.
