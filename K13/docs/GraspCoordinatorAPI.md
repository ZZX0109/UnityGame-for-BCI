# K2 — BimanualGraspCoordinator API

Decision layer that aggregates CONFIRMED per-finger contact events into grasp
state and coordinates two-handed handover of object ownership.

Namespace: `Neuralife.VirtualHand.Interaction.Grasp`.

## Why this coordinator exists

`FingerContactStateMachine` owns per-finger contact confirmation and its event
semantics are frozen — it is not redeveloped here, and raw `Contact` notices
are deliberately ignored by the coordinator (they are state-machine mirrors,
not grasp proof). No production type aggregated confirmed events into
hand-level grasp intent or tracked object ownership across a two-handed
exchange; this coordinator is that missing layer. It performs no collision
detection, owns no physics, infers no grip force, and does not re-interpret
contact distances as force.

## File

| File | Contents |
|---|---|
| `Assets/VirtualHand/Scripts/Runtime/Interaction/Grasp/BimanualGraspCoordinator.cs` | `BimanualGraspCoordinator`, `GraspMode`, `GraspTransitionType`, `GraspTransitionReason`, `GraspTransition`, `GraspModePolicy` |

## Grasp modes (configurable policies)

| Mode | Default requirement |
|---|---|
| `Pinch` | Thumb + Index |
| `Tripod` | Thumb + Index + Middle |
| `Power` | Thumb + at least 3 of {Index, Middle, Ring, Little} |

Policies are plain data (`GraspModePolicy`), passed to the constructor; the
default list is ordered so the mode with the most fingers wins. Replace or
extend the list without touching contact logic:

```csharp
var coordinator = new BimanualGraspCoordinator(GraspModePolicy.Defaults());
// or custom: new GraspModePolicy(GraspMode.Pinch, FingerContactFinger.Thumb, FingerContactFinger.Index)
// or pool-based: new GraspModePolicy(GraspMode.Power, new[]{Thumb},
//                  new[]{Index, Middle, Ring, Little}, minimumAdditionalFingers: 3)
```

## Event consumption contract

```csharp
// Only authority-gated events, in FingerContactEvent.Sequence order:
IReadOnlyList<GraspTransition> transitions = coordinator.ConsumeAuthorizedEvents(events);
// or one at a time: coordinator.ConsumeAuthorizedEvents(in contactEvent)

// Subscribe instead / as well:
coordinator.TransitionEmitted += t => ApplyToScene(t);
```

- Consumed types: `Down`, `Held`, `Up`, `Cancel`. `Contact` is ignored by design.
- The CALLER guarantees events passed here already passed the production
  authority gate. `Predicted`, Held-Display and `Mirrored` poses must be
  filtered out before calling — the coordinator grants no eligibility itself
  and never runs a second source arbiter.
- Only contacts sharing ONE `ObjectId` can form a grasp; different object ids
  are never merged into a single grasp.

## Source-epoch / tracking-loss entry point

```csharp
IReadOnlyList<GraspTransition> resets = coordinator.ResetHand(FingerContactHand.Left);
```

The caller invokes `ResetHand` when the Source Epoch changes or a hand loses
tracking. Pending handovers involving the hand are aborted
(`HandoverAborted`, reason `HandReset`) and an owned grasp is cancelled.

## Outputs

`GraspTransition` carries: `Type`, `ObjectId`, `OwnerHand`, `HasOwner`,
`ParticipatingFingers`, `Mode`, `Reason`, `TransitionSequence` (coordinator
counter, 1-based), `TriggeringEventSequence` (input event, when applicable),
`Time`.

| Type | Meaning |
|---|---|
| `GraspAcquired` | A configured finger combination on one object became satisfied on a free hand. |
| `GraspMaintained` | Participating finger set or mode changed while the grasp held. |
| `GraspReleased` | Owner released the last required finger through the normal `Up` path. |
| `GraspCancelled` | Owner contact ended through `Cancel` (tracking loss / object switch). |
| `HandoverPending` | The other hand formed a valid grasp on the owned object; ownership still with the owner. |
| `HandoverCompleted` | Owner released after pending AND the receiver still holds a valid grasp; ownership transferred. |
| `HandoverAborted` | Pending handover failed; reason distinguishes receiver-lost-grasp, receiver-not-stable, owner-cancelled, object-id-changed, hand-reset. |

## Handover state machine

```
owner holds object O
  └─ receiver Down/Held on O satisfies a grasp policy
       → HandoverPending (owner retains ownership)
            ├─ owner Up (normal) + receiver grasp valid → HandoverCompleted, ownership → receiver
            ├─ receiver Up/Cancel → HandoverAborted (ReceiverLostGrasp), owner keeps O
            ├─ owner Cancel → GraspCancelled + HandoverAborted (OwnerCancelled)
            ├─ owner Up while receiver grasp invalid → HandoverAborted (ReceiverNotStable), O unowned
            └─ caller ResetHand → HandoverAborted (HandReset)
```

Guarantees:

- Handover completion requires the receiver to hold a **valid grasp at the
  moment of transfer** — a receiver that never grasped never receives ownership.
- `Up` and `Cancel` take distinct paths: normal release can complete or
  release; `Cancel` cancels the owner grasp and aborts any pending handover.
- A spurious `Up` from the non-owning hand (no confirmed contact on that
  object on that hand) is ignored, never interpreted as a release.
- The pending handover tracks one object id; receiver contacts on a different
  object id never hijack it (abort reason `ObjectIdChanged` when the owner's
  situation changes object).

## Call example

```csharp
// After the authority gate approved this frame's events (both hands, sequence order):
foreach (var t in coordinator.ConsumeAuthorizedEvents(gatedEvents))
{
    switch (t.Type)
    {
        case GraspTransitionType.GraspAcquired:
            AttachObject(t.ObjectId, t.OwnerHand, t.ParticipatingFingers, t.Mode);
            break;
        case GraspTransitionType.HandoverCompleted:
            TransferOwnership(t.ObjectId, t.OwnerHand /* new owner */);
            break;
        case GraspTransitionType.GraspReleased:
        case GraspTransitionType.GraspCancelled:
            DetachObject(t.ObjectId);
            break;
        case GraspTransitionType.HandoverPending:
        case GraspTransitionType.HandoverAborted:
            UpdateHandoverUI(t);
            break;
        case GraspTransitionType.GraspMaintained:
            UpdateGripPose(t.ObjectId, t.ParticipatingFingers, t.Mode);
            break;
    }
}
```

## Non-goals (explicit)

- No Rigidbody constraint building, no collision detection, no second contact
  system, no grip-force inference, no contact-distance-as-force interpretation.
- No second tracking arbiter and no grasp eligibility for unapproved sources.
