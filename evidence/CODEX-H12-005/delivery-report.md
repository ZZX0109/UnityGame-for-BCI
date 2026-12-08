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

An additional standalone Windows player trial now records an actual spatial `Left.Middle` → `D` Down/Held/Up sequence through the shared Host-to-keyboard chain. Its complete 13,749-record export has one accepted/applied Down, one accepted Up, final text `d` against reference `d`, CER 0, and zero live episodes at export. The long calibration and 132.269 s hold make its computed WPM non-representative. Screenshots, the unmodified export and provenance are in `r24-standalone-keyboard-*`; this remains software replay evidence, not human or hardware input.

The same standalone build also records spatial piano input: `Left.Middle` touched D5 twice; the export contains two NoteOn events, one epoch-transition cancellation, one complete 16.349 s NoteOff, 3,606 raw records and zero active/open notes at export. The 127.097 s onset interval includes debugging time and is not a performance measure. The unmodified export and held/released views are in `r24-standalone-piano-*`; this is software replay (`measured=false`).

The expanded-target calibration remains a documented negative trial: the right index/middle previewed H/K at −0.001 m, short of the shared Host's −0.005 m enter threshold; after session reset its export contained zero candidates or downs. The 20 mm contact-box expansion then caused a targeted PlayMode regression: Q-center projection selected a lateral face, and the nominal top-down approach crossed E/W, producing `ewq`. Failure artifacts are `r24-expanded-height-arbitrary-finger-failed.xml` and `.log`.

The geometry is corrected to 12 mm analytic key boxes with 6 mm target-switch penetration, matching the 10 mm visual keycaps and preserving a top-face approach. The editor builder and 54 keyboard/piano target entries in the scene agree. The arbitrary-finger Q test passes 1/1 in `r24-safe-target-height-arbitrary-finger-playmode.xml`.

The full graphical CODEX-H12-005 scene PlayMode class passed 12/12 using Unity `2022.3.62f3c1` and the NVIDIA GeForce RTX 4060; receipt: `r24-current-graphics-playmode.xml` and `.log`. A preceding `-nographics` run reached the final screenshot assertion in 8/12 cases; its four failures were due to `GraphicsDeviceType.Null`, and the graphical rerun passed all cases. The run refreshed the ten-finger and piano evidence: ten distinct software-controlled fingers entered Q once (`qqqqqqqqqq`, 10 downs, edit distance 0, 242 raw events, zero active episodes; software-derived WPM 95.53); the 24-key piano export records E4 from Left.Ring and C4 from Right.Middle, two note-offs, and a 0.0001073 s onset offset. Captures: `r24-ten-finger-identities.png`, `r24-piano-spatial-contact.png`, and `r24-piano-bimanual-chord.png`. These are software replay results, not measurements of human movement or hardware input.

R24 PlayMode evidence is now written to R24-named files. Four legacy test outputs formerly overwrote R21/R22 evidence; the test fixture was corrected and the earlier artifacts restored. A follow-up scene-class run passed 12/12, with JSON exports and screenshots at `r24-shift-combination.*`, `r24-shift-tracking-loss.*`, `r24-function-keys-repeat.json`, and `r24-piano-repeat-interval.json`; receipt: `r24-evidence-ownership-playmode.xml` and sanitized `.log`.

The live task mapping was re-read from the main Blackboard on 2026-12-07 (version 3470): `CODEX-H12-005=BLOCKED` v4. The formal scheduler remains `SAFE_STOP` (72-hour deadline reached 2026-12-03 10:51:17 +08); this local implementation does not change Blackboard state, restart a cycle, or establish administrator acceptance. Real HID, PICO/OpenXR, optical hand tracking, and EEG/EMG inputs remain unverified; no clinical or rehabilitation-effect claim is made.

## Live control-plane and repository audit (read-only, 2026-12-07)

- The frozen task spec is `state/task_specs/CODEX-H12-005.v1.json`, SHA-256 `ff5bc9e0089c05b277f86e072434a268d3b21ed1d7250cfc3648778e70b4a082`. It names authorized R20 base `a0fb6473cadd44de2255b57c502783893540dea2`, the existing single Host/Router/contact-FSM route, and H12-022 as the sole keyboard-to-text consumer. The R24 branch merge-base is that exact R20 SHA.
- Blackboard dependencies at v3470: H12-022 `ACCEPTED` v25; H12-103 `ACCEPTED` v27; H12-106 `ACCEPTED` v30; H12-151 `ACCEPTED` v7; H12-020 `REVIEW_PENDING` v24; H12-105 `BLOCKED` v34. H12-105 remains reference-only and its acceptance is not inferred.
- `state/active_workspace_audit.json` was generated from Blackboard v2139, so it is historical and does not establish a current R24 workspace registration. The frozen task spec still records its original workdir as `VH72-dev-20261206/codex-h12-005`; the working checkout used here is the separate R24 branch `codex/h12-005-r24-interactive-input`.
- The pre-update audit recorded local/upstream HEAD `e2ea52e98dc695452d90ec0013d6af592ff8c01e`; after the user requested a GitHub update, commit `5836c2a020f5ee54a20f05172bb1ced5049737c6` was pushed to the same R24 feature branch. Follow-up geometry and runtime evidence are recorded in the current R24 branch worktree; the untracked `TempImportProbe` import artifact remains preserved. No Blackboard change, merge, or REVIEW_PENDING submission was made.
- Since that audit, local R24 commits `05ba546f` and `ea646c6e` add the standalone Windows build and spatial contact evidence. They have not been pushed while the formal scheduler remains `SAFE_STOP`; no Blackboard change, merge, or REVIEW_PENDING submission was made.

## Read-only GitHub and Blackboard recheck (2026-12-08)

- GitHub REST reports `ZZX0109/UnityGame-for-BCI` branch `codex/h12-005-r24-interactive-input` still at `0265755f4068030ab5a5a85d8bce3363318703aa` (2026-12-07 16:16 UTC). At the time of this read, local R24 HEAD was `a544851c261f1193154a398edb0e93067f0447a9`, six commits ahead of `origin`; keyboard and piano standalone evidence has not been pushed.
- The latest canonical task-map audit available to this R24 worktree remains Blackboard v3470 with frozen spec hash `ff5bc9e0089c05b277f86e072434a268d3b21ed1d7250cfc3648778e70b4a082`, recorded above from 2026-12-07. Other local worktree mirrors top out at v1638 and report `NOT_INITIALIZED` / `BLOCKED_NOT_PROVISIONED`, so they are treated as stale and do not replace the canonical audit.
- GitHub reads for the spec and `ops/virtual-hand-dev/blackboard.md` in `ZZX0109/BCI-Game` returned 404; code search returned no matches. Current explicit `SAFE_STOP` remains the governing constraint. No push, merge, task transition, or REVIEW_PENDING submission occurred.
- Read-only GitLab search for `CODEX-H12-005` returned no matching work item or merge request, and the visible `virtual-hand` issue board showed zero open and zero closed items. That UI result does not supersede the Blackboard task state.

## Post-audit GitHub update and evidence boundary (2026-12-08)

- After the read-only audit above, the user explicitly requested a GitHub update. The R24 feature branch was refreshed and confirmed non-divergent (`0` commits behind, `7` ahead) before pushing the existing commits. `git ls-remote` verified `codex/h12-005-r24-interactive-input` at `8f6ebf5578f960cff55752613ab3c7e6431b0ec3`. The push changed no files and did not merge, transition Blackboard, or submit REVIEW_PENDING.
- `Assets/VirtualHand/Experiments/DexterousInputLab/TempImportProbe/` and its `.meta` remain untracked and were not included.
- At that report time, a standalone Shift-plus-letter calibration trial had zero accepted events; it was not exported or counted. The previous PlayMode evidence was separate. The successful standalone Shift+D recheck below supersedes the earlier statement that manual Shift-combination evidence was missing.
- At that report time, no commits after `8f6ebf55` had been pushed. The later push to `375c9543` and follow-up evidence update are recorded below.

## Standalone recheck and GitHub follow-up (2026-12-08)

- On the user request to update GitHub, R24's non-divergent task branch was pushed from `8f6ebf55` to `375c9543`; that push contained only the two existing documentation/evidence commits and did not merge or submit REVIEW_PENDING.
- A subsequent standalone keyboard recheck produced a paired, trace-backed Left.Middle→D Down/Held/Up run. Its export and held/released screenshots are archived under `evidence/CODEX-H12-005/`; provenance and metric limits are recorded in `r24-windows-player-build.md`. These files are part of the follow-up R24 branch update.
- SAFE_STOP remains in effect. No formal cycle was started, no Blackboard task transition was made, and no REVIEW_PENDING submission occurred. `TempImportProbe/` and its `.meta` remain untracked and were excluded.

## Standalone Shift+D evidence (2026-12-08)

- Follow-up to the earlier `737b7cd5` branch push: a standalone trial recorded `Right.Thumb` Shift Down → `Left.Middle` D Down/Up → Shift Up. Both Down/Up episodes were accepted, the committed text was uppercase `D`, final active episodes were zero, and no typed refusals occurred. The raw event order, overlap, per-finger attribution, and metric limits are recorded in `r24-windows-player-build.md`.
- The paired export and held/released screenshots are archived under `evidence/CODEX-H12-005/`. They remain labeled software replay (`measured_device_input=false`, assistance false); WPM is not a performance result.
- The resulting evidence/report update stays on the R24 task branch. SAFE_STOP remains in effect; no cycle, merge, Blackboard transition, or REVIEW_PENDING submission was started.

## Standalone keyboard and piano follow-up (2026-12-08)

- Repeated keyboard trial: two accepted `Right.Thumb` A Down/Up episodes produced `aa`, CER 0, and zero active episodes. The trace is in `r24-standalone-keyboard-aa-repeat-20261208.json` with a runtime capture; single-A and two-hand Shift+A runs are archived alongside it.
- Piano trial: `Right.Index` F5 and `Right.Middle`/`Right.Ring` G5 generated three NoteOn and three NoteOff events, with two notes held concurrently, zero piano refusals, and `activeNotes=0` at export. Onset separation was 27.162 s; holds lasted 382–454 s because this was manual UI calibration and recovery, so those values are not playing-speed or natural-duration results. Evidence: `r24-standalone-piano-f5-g5-chord-20261208.json` and `.png`.
- All new standalone runs identify `input_source=replay`, `pose_source=software_replay_slider_control`, `measured=false`, and no automatic assistance. They demonstrate software-chain behavior, not tracked human motion or hardware input.
- Contact-router diagnostics now serialize non-finite float samples as JSON `null`, preserving valid JSON while the corresponding sample remains marked invalid. The R24 task remains under `SAFE_STOP`; no merge, task transition, or REVIEW_PENDING submission was made.
- Current-source targeted PlayMode verification: `CODEXH12005ScenePlayModeTests` passed 12/12 on Unity `2022.3.62f3c1`; the XML receipt is `r24-github-update-playmode.xml`. The raw Unity log remains local because it includes machine-local network metadata. This is software scene/contract verification, not hardware input evidence.
- Independent articulation check: `SoftwareReplayFingerCurlMovesOnlyItsOwnTip` passed 1/1 in `r24-independent-finger-curl-playmode.xml`. Setting only the right index curl to 0.5 moved joint 11's fingertip by more than 10 mm while the other four fingertip samples stayed within 1 μm; source provenance remains `replay` / `software_replay_slider_control`.
