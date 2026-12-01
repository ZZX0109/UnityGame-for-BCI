# Elena bilateral 20-channel audit

This branch publishes the test-only contribution from Kimi K3. The audit was executed against R11 commit `34457cc26c26af2785824053ca2e6cb9390220d4`. The original local audit commit is `7c91eb7c4044cd3bf6ac5a856e77ebf86ebeb1ab`.

| Verification | Observed result |
| --- | --- |
| Elena left and right rig controls | 20 active channels per side, 69 imported bones per side |
| Unexpected local motion of other fingers | 0° in the audited cases |
| Dedicated Unity EditMode tests | 6/6 |
| Negative controls | 8/8 |
| R11 audit-worktree EditMode assembly regression | 352/352 in the selected assembly |

The [channel mapping](ChannelMappingReport.md), [cross-talk report](CrossTalkReport.md), [negative controls](NegativeControlReport.md) and [redundancy audit](RedundancyAudit.md) link the measurements to the actual rig. Same-finger tip and control-bone responses are listed separately. These are asset and software measurements.

Reproduce the targeted tests with an installed Unity 2022.3.62f3c1 editor.

```powershell
powershell -NoProfile -File cycle01-kimi/tools/Run-ControlAudit.ps1 -UnityPath 'C:\Path\To\Unity.exe' -Tag local
```

The selected [XML results](TestResults) preserve test outcomes and use a placeholder for the original local project path. The published branch contains tests and evidence only.
