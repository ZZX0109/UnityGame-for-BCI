# GLM-H07-102 — Tracking-loss cancellation, recovery gating, frozen clock and event-ledger reset

Task: `GLM-H07-102` (H07, LONG-TERM-V112-102, P0) · Owner: glm · Route: `new-provider/glm-5.3-flash`, reasoning effort max, ZCode CLI session.

## What was built

`Assets/VirtualHand/Scripts/H07/glm-h07-102.cs` — `GLMH07102Runtime`, one tracking-loss event supervisor instance per hand side, over the accepted H08 contact-event surface (types consumed read-only; no shared production owner modified):

- **失追取消 (loss cancellation)**: the first lost/non-finite/stale report after a measured stretch injects exactly one `Cancel` per active (finger, object) episode — repeated lost reports are idempotent. No synthetic Down/Held/Up is ever generated, so there are zero ghost terminal events for short (1-report) and long (10-report) losses alike.
- **恢复门控 (recovery gating)**: after loss, producer events are typed-refused (`RefusedInLoss` / `RefusedInRecoveryGate`) until the hand reports measured for N consecutive reports (default 3); any lost report restarts the gate. There is no automatic full-assistance takeover — nothing is fabricated while the hand is not measured.
- **冻结时间 (frozen clock)**: the clock freezes at the last accepted measured timestamp; injected events carry it and it never advances during loss. A measured report at the same timestamp is accepted (zero-dt frames still count toward the gate); the clock only advances when a timestamp strictly moves forward. Producer events with strictly-older timestamps are refused.
- **事件重置 (ledger reset)**: gate completion emits one typed reset marker and clears the episode ledger, so post-recovery contacts open fresh episodes (same (finger, object) Down is legal again, not a duplicate).

Typed refusal codes for every dropped input (`RefusedSideMismatch`, `RefusedNotNewerTime`, `RefusedDuplicateDown`, `RefusedTerminalWithoutEpisode`, plus loss/gate suppression), per-instance state only (one hand never sees the other's loss), and provenance discipline: relayed producer events keep the producer's truth source; supervisor-injected events are labelled `InferredContact` — assistance/inference is never relabelled as engine or external measurement.

## Commands and results

- Worktree created at the frozen baseline: `agent/glm-h07-102` from `8c053ab` (accepted R15 integration descendant; clean at dispatch).
- `Unity.exe -batchmode -projectPath <worktree> -runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.GLMH07102Tests -testResults Logs/glm-h07-102-editmode-results.xml -log Logs/glm-h07-102-unity.log` → **12/12 passed, exit 0** (`evidence/GLM-H07-102-results.json` from the actual NUnit XML).

## Test matrix (all on synthetic inputs)

Short vs long loss (1 vs 10 lost reports) with zero ghost terminals; exactly-once cancellation with idempotent repeats; gate suppression and typed refusals during loss/gate; gate restart on interleaved loss; frozen-clock injection and stale-event refusal; post-reset fresh episode; duplicate-Down and orphan-terminal typed refusals; crossed-hand typed refusal; provenance preservation both directions; constructor guards; non-finite timestamp as loss-class; two-hand independence.

## Limitations / honest notes

- The supervisor is an event-plane capability slice: it consumes the accepted H08 event types and relays/refuses/injects; it does not itself read tracking hardware, drive the rig, or modify `FingerContactStateMachine`/`TrackingStabilityFilter` (shared production owners stay untouched per the freeze note).
- The reset marker piggybacks the `Contact` event kind with `ObjectId=-1` and a reserved `CancelReason` value, because the frozen H08 event type has no dedicated marker kind; consumers that filter on `ObjectId >= 0` are unaffected. A dedicated enum kind would require modifying the accepted H08 contract, which is out of scope here.
- Injected cancellations use `FingerContactTruthSource.InferredContact` as the closest available provenance label in the frozen enum; the injected-vs-relayed distinction is additionally carried by the typed `SupervisedOutput` wrapper, which is the authoritative signal.
- Software/synthetic evidence only; no device, patient or clinical claim.
