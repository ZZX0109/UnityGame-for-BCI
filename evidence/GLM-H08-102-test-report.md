# GLM-H08-102 — Ten-finger contact hysteresis, concurrency and neighbour mis-touch handling

Task: `GLM-H08-102` (H08, LONG-TERM-V112-102, P0) · Owner: glm · Route: `new-provider/glm-5.3-flash`, reasoning effort max, ZCode CLI session.

## What was built

`Assets/VirtualHand/Scripts/H08/glm-h08-102.cs` — `GLMH08102Runtime`, a ten-finger contact hysteresis supervisor consuming the accepted H08 sample/event surface (types used read-only; the accepted `FingerContactStateMachine` and other shared production owners are untouched):

- **空间迟滞 (spatial hysteresis)**: enter threshold (−2 mm signed distance) strictly below exit threshold (+2 mm). A confirmed episode stays alive anywhere inside the band; the dead zone between thresholds can neither reopen nor chatter an episode.
- **时间迟滞 (temporal debounce)**: a raw detection must persist for `debounceFrames` (default 2) consecutive samples in the enter zone before `Down` is relayed; the first sample relays the raw `Contact` notice. A candidate that leaves the zone early clears **silently** — because it never became a Down, no Up is ever emitted for it (zero ghost terminals).
- **多指并发 (concurrency)**: every finger owns an independent episode ledger; ten fingers can hold episodes simultaneously (verified across two hands × five fingers at identical timestamps). Held is relayed at most once per timestamp per finger; the event sequence is globally monotonic within the runtime.
- **相邻指误触 (neighbour mis-touch)**: while a finger holds an episode on object A, the first confirmation attempt of another finger on a *different* object is typed-refused (`RefusedNeighbourGuard`) — adjacent fingers share the contact frame and often get dragged in. A candidate that persists across the refusal is a deliberate press and confirms on the next debounce window. Same-object multi-finger grips are never guarded.
- **Terminal exactly-once**: `Up` only from a confirmed episode crossing the exit threshold; `CancelAll` (tracking loss) emits exactly one typed `Cancel` per confirmed episode at the loss clock, labelled `InferredContact`, idempotent; pending candidates clear without events.
- **Anomalous input**: non-finite distance/time, crossed-hand samples and stale (strictly older) timestamps are typed-refused with zero state change; provenance from the sample is preserved verbatim on every relayed event (never upgraded).

## Commands and results

- Worktree `agent/glm-h08-102` created from the frozen baseline `8c053ab` (accepted R15 integration descendant; clean at dispatch).
- `Unity.exe -batchmode -projectPath <worktree> -runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.GLMH08102Tests -testResults Logs/glm-h08-102-editmode-results.xml -log Logs/glm-h08-102-unity.log` → **11/11 passed, exit 0** (`evidence/GLM-H08-102-results.json` from the actual NUnit XML).

## Test matrix

Enter→Down→Held→Up happy path with exactly-once terminals; same-timestamp Held dedup; 20-cycle boundary chatter with exactly one surviving episode; transient-blip debounce with silent clear and fresh re-entry; simultaneous ten-finger Down/Up across two hands with monotonic sequence; neighbour-guard refusal once then persistent-press confirmation; same-object grip always allowed; invalid/stale typed refusals with no state change; CancelAll exactly-once with idempotence and frozen clock; constructor hysteresis/side guards; provenance preservation.

## Limitations / honest notes

- The neighbour guard is event-plane policy over caller-declared distances; it cannot measure physical object separation and therefore uses a refuse-once + persistence rule rather than a spatial-separation rule (the initial spatial-window design was abandoned because per-sample distance to a *neighbour's* object is not observable in the frozen sample type — disclosed here for the reviewer).
- The runtime supervises samples/events only; it does not drive the rig or replace the accepted `FingerContactStateMachine` downstream consumers.
- Software/synthetic evidence only; no device, patient or clinical claim. Grouped regression deferred to the integration checkpoint per the standing instruction.
