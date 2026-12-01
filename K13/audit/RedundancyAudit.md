# K13 Redundancy Audit

Per-file justification for everything added on this branch. Baseline R11
`34457cc`; no existing production file was modified.

## K1 — `Assets/VirtualHand/Scripts/Runtime/Control/Synergy/`

| File | Responsibility | Why existing code cannot do this |
|---|---|---|
| `HandSynergyBasis.cs` | Frozen basis data + encode/decode + JSON freeze/load | No production type carries a PCA basis; `HandRigProfile`/`ElenaNativeRigProfile` describe rig bindings, not a latent control subspace. |
| `HandSynergyDecoder.cs` | Projection, assistance mapping, arbitration, input rejection; offline `Fit` | No production arbitration between user intent and assistance exists; `HandRigDriver.SetControls` accepts a finished array and is frozen. The Jacobi fitter (~100 lines, stdlib only) exists solely so a basis frozen here matches the H15 Python reference bit-for-bit; it is not a new dependency and never runs at decode time. |
| `HandSynergyDecodeResult.cs` | Four separated outputs + provenance | Separation of user/assistance/final/counterfactual is a H15 contract requirement; no existing result type carries provenance tags. |

Redundancy checks:

- **No second 20-channel mapping**: `HandSynergyDecoder.ControlNames` documents
  the frozen order (identical to H05 `UNITY_CONTROL_TO_JOINT_AXIS` and to
  `HandRigDriver` channel 0..19); it labels diagnostics only and never drives
  the rig.
- **No second controller / IK / FK**: the decoder emits arrays; driving bones
  remains `HandRigDriver`'s job.
- **No new package dependency**: `manifest.json` untouched; serialization uses
  Unity's built-in `JsonUtility`; the eigendecomposition is hand-written
  against `System`/`System.Math` only.
- **No per-frame training**: `Fit` is static, documented editor/offline-only;
  runtime `Decode` touches no covariance code.

## K2 — `Assets/VirtualHand/Scripts/Runtime/Interaction/Grasp/BimanualGraspCoordinator.cs`

| Type | Responsibility | Why existing code cannot do this |
|---|---|---|
| `BimanualGraspCoordinator` | Aggregate confirmed contact events into grasp state; own object ownership; run the handover state machine | `FingerContactStateMachine` is per-finger by design and its semantics are frozen; nothing aggregates events across fingers/hands or tracks ownership. |
| `GraspModePolicy` | Configurable Pinch/Tripod/Power requirements | Grasp policy is a separate concern from contact confirmation; hardcoding modes in the state machine was explicitly out of scope. |
| `GraspTransition` / `GraspTransitionType` / `GraspTransitionReason` | Structured outputs with reason and sequence traceability | No existing type describes grasp-level or handover-level changes. |

Redundancy checks:

- **No second contact state machine**: the coordinator consumes only the
  confirmed events the production machine emits; raw `Contact` notices are
  ignored; no thresholds, debounce or collision logic is duplicated.
- **No second source arbiter**: eligibility is the caller's job
  (`ConsumeAuthorizedEvents` input contract); there is no Predicted/Display/
  Mirrored handling inside.
- **No physics**: no Rigidbody constraints, no force inference, no
  contact-distance interpretation.
- **No unused Manager**: the coordinator is a plain class; no MonoBehaviour
  singleton, no scene object, no automatic instantiation.

## Known limits handed to Codex

- No frozen basis asset shipped with this branch; `LoadJson` awaits the
  research-side freeze (or offline `Fit`).
- Formal NUnit coverage intentionally not added on this branch (task split).
  Compile check only: `K13/tools/CompileCheck.ps1`.
