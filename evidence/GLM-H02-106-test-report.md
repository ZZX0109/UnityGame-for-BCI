# GLM-H02-106 — Individual ROM, natural coupling, per-finger temporal limits and reachability diagnosis

Task: `GLM-H02-106` (H02, LONG-TERM-V112-106, P0) · Owner: glm · Route: `new-provider/glm-5.3-flash`, reasoning effort max, ZCode CLI session.

## What was built

`Assets/VirtualHand/Scripts/H02/glm-h02-106.cs` — `GLMH02106Profile`, a per-individual hand motion profile layered over the accepted (GLM-H02-022, commit 31d8770) `JointCommandComposer` primitives:

- **个体 ROM (individual ROM)**: whole-finger (`SetFingerRom`) and single-channel (`SetChannelRom`) ranges, individually configurable at any time, clamped to the frozen 0..1 control contract, validated (finite, min<=max) with typed refusals that preserve the previous configuration. Fingers are independent: retuning one finger's ROM never moves another's channels.
- **自然耦合 (natural coupling)**: a symmetric, individually configurable fraction matrix routes a declared portion of each neighbour's target into a finger's channels (0 = none, self fixed at 1); contributions are bounded by the receiving channel's ROM. Non-finite neighbour targets contribute nothing.
- **速度/加速度限制 (individually configurable limits)**: per-channel temporal bounds owned by the profile and exposed for composer construction, so each finger can be individually fast or slow.
- **不可达诊断 (unreachability diagnosis)**: `DiagnoseReachability` computes, per finger, a typed verdict from the same limit data the composer enforces — `Reached` / `OutsideRom` / `TimeBudgetExceeded` (closed-form trapezoidal minimum-time profile) / `InvalidTarget`.
- **异常不生成越权事件；来源不丢失**: non-finite or out-of-contract targets produce a typed `InvalidTarget` verdict carrying the source finger identity and leave all channels untouched; construction refuses non-finite limits. No static state; the profile is one per hand.

The accepted composer itself was vendored unmodified under `Scripts/Runtime/Control/` (its branch is not merged into the R15 integration baseline), and the integration test drives profile-composed targets through `JointCommandComposer.Compose` with a settle loop, asserting the same individual ROM ceiling the profile diagnosed.

## Commands and results

- Worktree `agent/glm-h02-106` created from the frozen baseline `8c053ab` (accepted R15 integration descendant; clean at dispatch).
- `Unity.exe -batchmode -projectPath <worktree> -runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.GLMH02106Tests -testResults Logs/glm-h02-106-editmode-results.xml -log Logs/glm-h02-106-unity.log` → **9/9 passed, exit 0** (`evidence/GLM-H02-106-results.json` from the actual NUnit XML).

## Test matrix

Per-finger ROM clamp with cross-finger independence (ceiling and floor); ROM configuration refusals preserving prior state; natural-coupling routing, symmetry and configuration refusals; per-finger temporal-limit divergence on the same reachability query; `OutsideRom`/`InvalidTarget`/`Reached` verdicts including the exact ROM edge; anomalous (NaN) target producing no channel event while keeping source identity; constructor guards against non-finite/contract-violating limits; composer integration with settle.

## Limitations / honest notes

- Coupling is a declared-fraction blend, not a biomechanical tendon model; the coupled contribution formula (neighbour average scaled by the fraction, ROM-bounded) is a deterministic software approximation and is disclosed as such.
- The time-budget diagnosis assumes a rest-to-target trapezoidal profile; it is a conservative feasibility check, not a trajectory planner.
- Synthetic/software-only evidence; no device, patient or clinical claim. Grouped regression deferred to the integration checkpoint per the standing instruction.
