# K1 — HandSynergyDecoder API

C# runtime counterpart of the frozen H15 Python reference
(`BCI-Game/research/virtual_hand/synergy_decoder.py`, research commit `c7c1161`).
No PCA training or eigendecomposition runs at runtime: the decoder consumes a
frozen `HandSynergyBasis` and performs projection, assistance mapping and
arbitration only.

## Files and responsibilities

| File | Type | Responsibility |
|---|---|---|
| `Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyBasis.cs` | `HandSynergyBasis` | Frozen basis data: mean + orthonormal components + latent scales. `Encode`/`Decode`, JSON freeze/load (`ToJson` / `LoadJson` / `Load`). |
| `Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyDecoder.cs` | `HandSynergyDecoder` | `Decode`, `Arbitrate`, `AssistanceCommand`, `Project`, `BoundViolations`, per-control bounds, authority validation. Also hosts the offline `Fit` (editor-only freezing) and `HandSynergyFitter` (deterministic Jacobi, stdlib only). |
| `Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyDecodeResult.cs` | `HandSynergyDecodeResult` | The four separated outputs + provenance tags + `AssistEffect()`. |

Namespace: `Neuralife.VirtualHand.Control.Synergy`.

Why these types exist: nothing in production carried a frozen synergy basis or
performed shared-control arbitration; `HandRigDriver` only accepts finished
20-control arrays. The decoder produces exactly those arrays.

## Channel order (frozen contract)

Index 0..19 — identical to the H05 `UNITY_CONTROL_TO_JOINT_AXIS` order and to
`HandRigDriver.SetControls`:

```
0 Thumb.CMC.flexion   1 Thumb.MCP.flexion  2 Thumb.IP.flexion  3 Thumb.opposition
4 Index.MCP.flexion   5 Index.PIP.flexion  6 Index.DIP.flexion 7 Index.spread
8 Middle.MCP.flexion  9 Middle.PIP.flexion 10 Middle.DIP.flexion 11 Middle.spread
12 Ring.MCP.flexion   13 Ring.PIP.flexion  14 Ring.DIP.flexion 15 Ring.spread
16 Little.MCP.flexion 17 Little.PIP.flexion 18 Little.DIP.flexion 19 Little.spread
```

A decoded `FinalOutput` can be handed to `HandRigDriver.SetControls` unchanged.

## Loading a frozen basis

```csharp
// From a frozen JSON (e.g. TextAsset frozen by the research pipeline):
var basis = HandSynergyBasis.Load(jsonText);            // or Load(textAsset)

// Or construct explicitly:
var basis = new HandSynergyBasis(mean, components, latentScale,
                                 eigenvalues, explainedVarianceRatio,
                                 sampleCount, requestedRank, isSynthetic: true);
```

Provenance rule: a basis fitted from synthetic samples keeps
`IsSynthetic == true` and must never be labelled a real-user measurement.

Freezing a new basis (editor/offline only, never per frame):

```csharp
var basis = HandSynergyDecoder.Fit(samples, rank: 4);   // deterministic Jacobi, H15-parity
File.WriteAllText(path, basis.ToJson());                // hand to runtime via LoadJson
```

## Decoding

```csharp
var decoder = new HandSynergyDecoder(basis, authority: 1f);
HandSynergyDecodeResult result = decoder.Decode(
    intent:      new[] { 1.0f, -0.5f, 0.25f, 0.0f },   // latent user intent, <= basis.Rank
    assistance:  new[] { 0.5f, 0.0f,  0.0f,  0.0f },   // latent assistance, or null
    authority:   0.7f);                                 // optional per-call override, 0..1

float[] toDriver = result.FinalOutput;                  // -> HandRigDriver.SetControls
float[] userView  = result.UserOnly;                    // what the user asked for
float[] command   = result.AssistanceCommand;           // unclamped assistance increment
float[] whatIf    = result.CounterfactualNoAssistance;  // same arbitration at authority 0
float[] delta     = result.AssistEffect();              // per-channel final - counterfactual
```

Provenance is carried on the result (`UserOnlyProvenance == ModelPrediction`,
`AssistanceProvenance == AssistanceCommand`; the final vector is the
`FINAL_OUTPUT`). The four arrays are separate objects, never aliased.

## Guarantees (H15 contract)

- Zero assistance (`null` or all-zero latent) ⇒ `AssistanceCommand` is exactly
  `+0.0` on every channel ⇒ `FinalOutput` is **bit-identical** to `UserOnly`
  (not merely close).
- The counterfactual re-runs the same `Arbitrate` at authority 0 — a genuine
  computation, not a copy.
- `final = clamp(user_only + authority * assistance_command)` with per-control
  bounds (default `[0,1]` on all 20); the assistance command itself is never
  clamped before arbitration.
- Every output is finite and within bounds.

## Rejection rules (explicit, loud)

| Input problem | Behaviour |
|---|---|
| intent / assistance latent longer than `basis.Rank` | `ArgumentException` (extra intent rejected, not truncated) |
| NaN / Infinity in any input vector | `ArgumentException` with the offending index |
| wrong vector length (not 20) | `ArgumentException` |
| authority outside `[0, 1]` or non-finite | `ArgumentOutOfRangeException` / `ArgumentException` (rejected, not clamped) |
| `Decode` before a basis is set | `InvalidOperationException` |
| malformed basis JSON / missing components | `ArgumentException` |

Decode performs no per-frame allocations beyond its result arrays; the basis
arrays are read through internal accessors without cloning.

## What this module does NOT do

- No runtime PCA retraining, no per-frame covariance/eigendecomposition
  (`Fit` is editor/offline only).
- No new external matrix/ML dependency (Jacobi is ~100 lines, stdlib only).
- Does not touch `HandRigDriver`, `HandInputRouter`, `ControllerHandPair`,
  `XRHandsPoseProvider`, the 26-joint frame contract, or the 20-control mapping.
