# K13 — Codex Integration Guide

Scope of this branch (`codex/kimi-k3-runtime-development-20261201`, baseline
R11 `34457cc26c26af2785824053ca2e6cb9390220d4`): two production-callable
runtime modules. Nothing else was touched.

## Delivered files

### K1 — synergy decoder (`Neuralife.VirtualHand.Control.Synergy`)

| Path | Change |
|---|---|
| `Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyBasis.cs` | new |
| `Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyDecoder.cs` | new |
| `Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyDecodeResult.cs` | new |

### K2 — grasp coordinator (`Neuralife.VirtualHand.Interaction.Grasp`)

| Path | Change |
|---|---|
| `Assets/VirtualHand/Scripts/Runtime/Interaction/Grasp/BimanualGraspCoordinator.cs` | new |

### Docs / tooling

| Path | Purpose |
|---|---|
| `K13/docs/SynergyDecoderAPI.md` | K1 API, contract, rejection rules |
| `K13/docs/GraspCoordinatorAPI.md` | K2 API, handover state machine |
| `K13/audit/RedundancyAudit.md` | why-no-redundancy statement per file |
| `K13/tools/CompileCheck.ps1` | re-runnable batchmode compile check |

## Integration: K1 (intent → HandRigDriver)

1. Freeze or load a basis:
   - Preferred: deserialize research-side JSON once at startup
     (`HandSynergyBasis.LoadJson`). Expected fields are documented in
     `HandSynergyBasis.ToJson` output (`format`, `mean`, `components[].values`,
     `latentScale`, `eigenvalues`, `explainedVarianceRatio`, `sampleCount`,
     `requestedRank` (-1 = none), `isSynthetic`).
   - Offline regeneration: `HandSynergyDecoder.Fit(samples, rank)` mirrors the
     H15 Python Jacobi exactly; freeze with `ToJson()`. Editor/offline only.
2. Per BCI frame:

```csharp
HandSynergyDecodeResult r = _decoder.Decode(userLatent, assistLatent, authority);
if (r.BoundViolations.Count == 0)            // always true post-arbitration; kept for audit
    _driver.SetControls(r.FinalOutput);      // HandRigDriver.SetControls, 20 floats
```

3. Provenance for logging/UI: `r.UserOnly` (MODEL_PREDICTION),
   `r.AssistanceCommand` (ASSISTANCE_COMMAND, unclamped),
   `r.FinalOutput` (FINAL_OUTPUT), `r.CounterfactualNoAssistance`,
   `r.AssistEffect()`.

4. Defaults: bounds `[0,1]` ×20; authority `1.0`. Both overridable per call.
   Zero assistance ⇒ `FinalOutput` bit-identical to `UserOnly` (H15 contract).

### K1 integration checklist for Codex

- [ ] Wire the BCI latent source into `Decode` (dimension ≤ `basis.Rank`).
- [ ] Route `FinalOutput` to `HandRigDriver.SetControls` (no reordering needed).
- [ ] Decide the assistance authority source (fixed, adaptive, or per-task).
- [ ] Keep `IsSynthetic` provenance visible in any UI claiming user intent.
- [ ] Add EditMode tests: zero-assistance bit-exactness, authority rejection,
      rank-mismatch rejection, frozen-basis JSON roundtrip. (Left to Codex per
      task split; only a compile check was run on this branch.)

## Integration: K2 (grasp aggregation + handover)

1. Instantiate once: `new BimanualGraspCoordinator()` (default policies) or
   pass custom `GraspModePolicy[]`.
2. After the production authority gate emits confirmed
   `FingerContactEvent`s, feed them in `Sequence` order:

```csharp
var transitions = _coordinator.ConsumeAuthorizedEvents(gatedEvents);
```

3. React to transitions (attach/detach object, UI, ownership bookkeeping) —
   example switch in `GraspCoordinatorAPI.md`.
4. On Source Epoch change or per-hand tracking loss:
   `_coordinator.ResetHand(hand)`.
5. Do NOT feed raw `Contact` notices (ignored anyway) or ungated sources
   (Predicted / Held-Display / Mirrored) — the coordinator trusts its input.

### K2 integration checklist for Codex

- [ ] Insert the coordinator downstream of the authority gate that already
      filters FingerContactStateMachine events.
- [ ] Map `ObjectId` to scene objects; attach/detach on GraspAcquired /
      GraspReleased / GraspCancelled / HandoverCompleted.
- [ ] Call `ResetHand` from the existing source-epoch / tracking-loss path.
- [ ] Add EditMode tests per failure case (receiver-lost, owner-cancel,
      object-id change, spurious Up, both-hands-lost). (Left to Codex.)

## Dependency relationships (unchanged production code)

| Module | Depends on | Used by |
|---|---|---|
| K1 | `HandSynergyBasis` (new), `UnityEngine.JsonUtility` | planned: BCI latent source → `HandRigDriver` |
| K2 | `FingerContactEvent` (existing, frozen semantics) | planned: authority-gated event stream |

Explicitly NOT modified (per task constraints): `HandRigDriver`,
`HandInputRouter`, `ControllerHandPair`, `XRHandsPoseProvider`,
`FingerContactStateMachine`, the 26-joint frame contract, the 20-control
mapping, `Packages/manifest.json`, `ProjectSettings`.

## Verification status on this branch

- Unity 2022.3.62f3c1 batchmode compile: PASS (log `K13/logs/compile-*.log`).
- No NUnit tests added (formal testing is Codex's scope this round).
- No frozen basis JSON is shipped yet: the decoder loads whatever
  research/Codex freezes (`LoadJson`). `Fit` is available offline to produce it.
