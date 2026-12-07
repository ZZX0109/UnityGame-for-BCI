# CODEX-H12-005 delivery snapshot

> **Historical snapshot — superseded by R24.** This report records the earlier R20/R21 checkpoint and its then-current Replay/contact authorization gap. The later R24 implementation enables the existing task-scoped software Replay contact seam through `DexterousInputLabBridge` and verifies spatial input through the shared Host chain; see [r24-reference-integrity-attempt.md](r24-reference-integrity-attempt.md) and its linked run evidence. This change does not add a second Host or bypass the shared contact state machine. R24 evidence is still software Replay evidence (`measured_device_input=false`), not live hand tracking or device input. The earlier checkpoint details below remain as historical provenance.

## Baseline and scope

- Authorized R20 base: `a0fb6473cadd44de2255b57c502783893540dea2`.
- Worktree/branch: `VH72-dev-20261206/codex-h12-005`, `agent/codex-h12-005-dexterous-input-lab-20261206`.
- Unity: `2022.3.62f3c1`.
- Accepted source revisions and preserved asset GUIDs: see [baseline-manifest.json](baseline-manifest.json).
- Formal cycle remains `SAFE_STOP`; no other worktree, Host, Router, shared FSM, or Elena prefab was changed.

## Implemented in this worktree

- Added the `DexterousInputLab` scene and editor builder with Keyboard, Piano, Free Practice, First-person and External view controls, bilateral existing Elena hands, and independent wrist/finger pose controls.
- Reused the H12-022 keyboard consumer and H12-103 function-key behavior. The spatial board has A–Z plus separate Space, Backspace, Enter and Shift targets.
- Added stable ten-actor fingertip identity/frame adapters and a single scene adapter that calls the existing Host contact API and drains the Host exactly once per frame. The same drained batch is routed to the keyboard bridge and piano consumer.
- Added the two-octave piano consumer, independent note voices, visual held-key state, note/release/cancel ledger, per-onset delta timing and provenance fields.
- Added integrated raw-trace export and screenshot capture. The piano consumer now preserves each Host event, including Contact candidates and Held continuations, with its candidate/accepted/rejected decision, application result, refusal, episode identity and frame provenance. JSON exporters encode non-finite numbers as `null` and escape JSON control characters. The piano sample JSON is emitted by `VirtualPianoLabDriver.ExportTrace()` in an EditMode fixture; it is synthetic, uses `measured:false`, and is not human-performance evidence.

## Call chain and present boundary

Pose controls feed the existing `XRHandsPoseProvider → HandInputRouter → HandRigDriver` chain. The scene adapter samples the Elena fingertips, then calls `VirtualHandHost.TryGetContactFrame → SubmitFingerContact → DrainFingerContactEvents` once and dispatches accepted events to the H12-022 text bridge and piano driver.

The saved scene does not currently get authorized contact frames from its software Replay pose source. The existing Host requires an internal deterministic-Replay contact opt-in for that source. The scene intentionally does not enable that opt-in or bypass the Host. The outstanding admin scope request is `MSG-CODEX-H12-005-POSE-INPUT-BOUNDARY-20261206`. The PlayMode test records this limitation: pose UI and shared chain load, but no Host contact submissions or text events occur. Therefore free ten-finger typing, piano performance and actual event export from the saved scene are **not yet accepted**. The implementation is not ready for a unified production version.

## Evidence

- EditMode: [EditMode-final.xml](EditMode-final.xml), 4/4 passed, process exit 0; log [unity-editmode-final.log](unity-editmode-final.log).
- PlayMode: [PlayMode-final.xml](PlayMode-final.xml), 1/1 passed, process exit 0; log [unity-playmode-final.log](unity-playmode-final.log). The test verifies one Host/Router, two existing rig drivers, 30 keyboard targets, 24 piano targets, one drain per frame, and the current unauthorized-software-contact boundary.
- Actual Unity run screenshots: [FirstPerson.png](FirstPerson.png) and [ExternalPose.png](ExternalPose.png). Both show the existing bilateral Elena hands and scene UI; the external capture also shows a changed left index pose.
- Exporter-generated synthetic sample: [Piano-export-example.synthetic.json](Piano-export-example.synthetic.json), four note events, zero refusals, `measured:false`, source `synthetic_test_fixture`.
- Scene build log: [unity-build.log](unity-build.log).

### Raw-event and export regression check

- Targeted EditMode run: [EditMode-raw-trace-r1.xml](EditMode-raw-trace-r1.xml), 10/10 passed, 0 failed or skipped; Unity log [unity-editmode-raw-trace-r1.log](unity-editmode-raw-trace-r1.log). The filter was `CODEXH12005ConsumerTests`.
- The added piano regression covers Contact, Down, Held, Up, invalid-time and unknown-object events, decision/application outcomes, episode identity, epoch/revision, source-change and assistance context, and control-character escaping. The keyboard regression checks non-finite contact serialization and control-character escaping.
- Both generated synthetic JSON examples parse successfully after the run. Their values remain software fixtures, not measured user input or human-performance evidence.

### Current-head Unity Play Mode capture

- Captured from the actual Unity Editor Play Mode on 2026-12-06 at source HEAD `1cab701d11b3cfc7c00af34bbbd7c80d1fb946b5`: [UnityPlayMode-1cab701.png](UnityPlayMode-1cab701.png), SHA-256 `9310F2E435A2E1F846A01055F1F58420C7572E4E2A6C787DF43B8C8DCAEB5FD8`.
- The image shows the current scene runtime with both Elena hand models, the keyboard and piano boards, mode/view controls, text area, and pose sliders. Play Mode was exited after capture.
- This is scene-presence evidence only. No contact input was performed; it does not establish free typing, piano input, text/note event export, or ten independent finger control.

## Current decision

This is a reviewable partial implementation, not a completed acceptance. Keep the production gate closed until the administrator resolves the software Replay/contact-source boundary or identifies an already supported authorized path. No hardware, participant, clinical, or rehabilitation-effect claim is made.
