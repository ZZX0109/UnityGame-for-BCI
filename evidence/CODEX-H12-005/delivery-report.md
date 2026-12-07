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

## Historical call chain and boundary before R24

Pose controls feed the existing `XRHandsPoseProvider → HandInputRouter → HandRigDriver` chain. The scene adapter samples the Elena fingertips, then calls `VirtualHandHost.TryGetContactFrame → SubmitFingerContact → DrainFingerContactEvents` once and dispatches accepted events to the H12-022 text bridge and piano driver.

At the time of this checkpoint, the saved scene did not get authorized contact frames from its software Replay pose source. The existing Host required an internal deterministic-Replay contact opt-in for that source. The scene did not enable that opt-in or bypass the Host. The outstanding admin scope request was `MSG-CODEX-H12-005-POSE-INPUT-BOUNDARY-20261206`. The PlayMode test recorded this limitation: pose UI and shared chain loaded, but no Host contact submissions or text events occurred. R24 later enabled the existing scene-scoped replay seam through `DexterousInputLabBridge`; see the current R24 evidence below.

## Historical evidence at the earlier checkpoint

- EditMode: [EditMode-final.xml](EditMode-final.xml), 4/4 passed, process exit 0; log [unity-editmode-final.log](unity-editmode-final.log).
- PlayMode: [PlayMode-final.xml](PlayMode-final.xml), 1/1 passed, process exit 0; log [unity-playmode-final.log](unity-playmode-final.log). The test verifies one Host/Router, two existing rig drivers, 30 keyboard targets, 24 piano targets, one drain per frame, and the current unauthorized-software-contact boundary.
- Actual Unity run screenshots: [FirstPerson.png](FirstPerson.png) and [ExternalPose.png](ExternalPose.png). Both show the existing bilateral Elena hands and scene UI; the external capture also shows a changed left index pose.
- Exporter-generated synthetic sample: [Piano-export-example.synthetic.json](Piano-export-example.synthetic.json), four note events, zero refusals, `measured:false`, source `synthetic_test_fixture`.
- Scene build log: [unity-build.log](unity-build.log).

### Raw-event and export regression check

- Targeted EditMode run: [EditMode-raw-trace-r1.xml](EditMode-raw-trace-r1.xml), 10/10 passed, 0 failed or skipped; Unity log [unity-editmode-raw-trace-r1.log](unity-editmode-raw-trace-r1.log). The filter was `CODEXH12005ConsumerTests`.
- The added piano regression covers Contact, Down, Held, Up, invalid-time and unknown-object events, decision/application outcomes, episode identity, epoch/revision, source-change and assistance context, and control-character escaping. The keyboard regression checks non-finite contact serialization and control-character escaping.
- Both generated synthetic JSON examples parse successfully after the run. Their values remain software fixtures, not measured user input or human-performance evidence.

### Unity Play Mode capture at the earlier source head

- Captured from the actual Unity Editor Play Mode on 2026-12-06 at source HEAD `1cab701d11b3cfc7c00af34bbbd7c80d1fb946b5`: [UnityPlayMode-1cab701.png](UnityPlayMode-1cab701.png), SHA-256 `9310F2E435A2E1F846A01055F1F58420C7572E4E2A6C787DF43B8C8DCAEB5FD8`.
- The image shows the current scene runtime with both Elena hand models, the keyboard and piano boards, mode/view controls, text area, and pose sliders. Play Mode was exited after capture.
- This is scene-presence evidence only. No contact input was performed; it does not establish free typing, piano input, text/note event export, or ten independent finger control.

## Decision at the earlier checkpoint

This is a reviewable partial implementation, not a completed acceptance. Keep the production gate closed until the administrator resolves the software Replay/contact-source boundary or identifies an already supported authorized path. No hardware, participant, clinical, or rehabilitation-effect claim is made.

## R24 status

The R24 implementation is documented in [r24-reference-integrity-attempt.md](r24-reference-integrity-attempt.md), which records the current scene-scoped software Replay contact path, ten-finger keyboard and piano tests, configurable piano layout, exports, and the actual Unity Play Mode Q trial. That trial was manually controlled through the existing pose sliders and produced two accepted Q key-downs, two key-ups, and final text `qq`; it remains software input (`measured_device_input=false`), not a human or hardware measurement.

The subsequent expanded-target calibration is a negative result, not an additional successful typing trial: the right index and middle previewed H/K at −0.001 m, while the shared Host requires −0.005 m for contact entry and two fresh samples. Its exported trial has zero keyboard downs and empty text after session reset. The optional diagnostic UI now exposes this threshold and the keyboard's most recent refusal/event. Runtime, ContactGrasp, ContactGrasp.Editor, and PlayTests assemblies all passed an isolated compile using the current source and Unity's Bee/Roslyn response files, with output redirected to a temporary directory; The diagnostic panel was later observed live in the R24 PlayMode window. It displayed the 5 mm Host entry/release gates, last refusal `missing_routed_frame:Left`, and zero current keyboard candidates and accepted downs. This confirms the updated diagnostic UI loaded in the running editor, but adds no successful contact trial or hardware-input evidence. See the R24 evidence report and [isolated compile receipt](r24-isolated-compile.md) for exact scope and limits.

The live task mapping was re-read from the main Blackboard on 2026-12-07 (version 3470): `CODEX-H12-005=BLOCKED` v4. The formal scheduler remains `SAFE_STOP` (72-hour deadline reached 2026-12-03 10:51:17 +08); this local implementation does not change Blackboard state, restart a cycle, or establish administrator acceptance. Real HID, PICO/OpenXR, optical hand tracking, and EEG/EMG inputs remain unverified; no clinical or rehabilitation-effect claim is made.

## Live control-plane and repository audit (read-only, 2026-12-07)

- The frozen task spec is `state/task_specs/CODEX-H12-005.v1.json`, SHA-256 `ff5bc9e0089c05b277f86e072434a268d3b21ed1d7250cfc3648778e70b4a082`. It names authorized R20 base `a0fb6473cadd44de2255b57c502783893540dea2`, the existing single Host/Router/contact-FSM route, and H12-022 as the sole keyboard-to-text consumer. The R24 branch merge-base is that exact R20 SHA.
- Blackboard dependencies at v3470: H12-022 `ACCEPTED` v25; H12-103 `ACCEPTED` v27; H12-106 `ACCEPTED` v30; H12-151 `ACCEPTED` v7; H12-020 `REVIEW_PENDING` v24; H12-105 `BLOCKED` v34. H12-105 remains reference-only and its acceptance is not inferred.
- `state/active_workspace_audit.json` was generated from Blackboard v2139, so it is historical and does not establish a current R24 workspace registration. The frozen task spec still records its original workdir as `VH72-dev-20261206/codex-h12-005`; the working checkout used here is the separate R24 branch `codex/h12-005-r24-interactive-input`.
- Local HEAD and its GitHub upstream are both `e2ea52e98dc695452d90ec0013d6af592ff8c01e` (ahead/behind `0/0`). At the pre-update audit, R24 source, scene, and evidence changes were uncommitted; the untracked `TempImportProbe` import artifact was preserved and untouched. No Blackboard change, merge, or REVIEW_PENDING submission was made.
- Read-only GitLab search for `CODEX-H12-005` returned no matching work item or merge request, and the visible `virtual-hand` issue board showed zero open and zero closed items. That UI result does not supersede the Blackboard task state.
