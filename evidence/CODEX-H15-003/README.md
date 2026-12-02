# CODEX-H15-003 execution evidence

Scope: guarded production MANUAL/REPLAY ingress for bilateral 20-channel
controls and rigid wrist poses through the existing Host/Router/HandRigDriver
single-writer chain.

Specification and integration files:

- `CodexIntegrationGuide.md` — API, lifecycle, priority and safety boundary.
- `expected-ingress-decisions.json` — reviewable expected decisions for the
  deterministic targeted fixture.

`expected-ingress-decisions.json` remains a specification fixture, not a test
receipt. The independent Unity receipts are the two XML files below.

## Independent execution

Unity `2022.3.62f3c1` China build was executed in batchmode with `-nographics`,
the exact worktree as `-projectPath`, and no `-quit` (this editor exits after
the test runner completes).

| Platform | Filter | Result | Receipt | SHA-256 |
|---|---|---:|---|---|
| EditMode | `Neuralife.VirtualHand.Tests.AuthorizedManualIngressTests` | 11/11 passed, exit 0 | `AuthorizedManualIngressEditMode.xml` | `abbe4d1682defa7448825fbfcd3896f41f7a37eb7dd40566966133fc7379c602` |
| PlayMode | `Neuralife.VirtualHand.PlayTests.AuthorizedManualIngressPlayModeTests` | 4/4 passed, exit 0 | `AuthorizedManualIngressPlayMode.xml` | `be167b52d9bee7158fc5393ecef4a5e6c590a7a3041bcc0bc15cbe489f520eed` |

Final run times were 2026-12-03 01:37:55 and 01:40:10 +08:00. The paired
`.log` files preserve the editor/import trace.

The first real executions exposed lifecycle defects that the original static
compile could not detect: plain EditMode fixtures had not initialized the
production lifecycle; Host disable did not synchronously revoke grants; a
wrist-only fixture treated Elena's authored `0.5` spread as zero; and hidden
first-person hands could not initialize or accept a software lane. The final
implementation initializes the claimed rig without revealing it, preserves
the one-router writer, exposes an admitted wrist only to break the cold-start
visibility cycle, and updates hidden authorized hands without bypassing display
policy. Failed intermediate receipts were overwritten by the final runs; their
causes and fixes are recorded here rather than represented as passing evidence.

The implementation deliberately leaves contact, ownership, grasp coordination,
and physical execution files untouched. Software frames remain software-only
and cannot become qualified DEVICE measurements.
