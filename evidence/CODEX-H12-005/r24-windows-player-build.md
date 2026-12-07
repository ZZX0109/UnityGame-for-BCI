# R24 Windows x64 player build receipt

- Unity: `2022.3.62f3c1` (DX11), R24 worktree `codex/h12-005-r24-interactive-input`.
- Build entry: `Neuralife > Experiments > Build Dexterous Input Lab Player...`.
- Scene list passed to `BuildPipeline.BuildPlayer`: only `Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity`.
- Target: `StandaloneWindows64`.
- Result: `Succeeded`; Unity Editor.log reported total player size `98,689,841` bytes.
- Executable: `C:/Users/Ait/Desktop/Neuralife-R24-build-20261208/DexterousInputLab_20261208_023635.exe` (`666,624` bytes).
- Executable SHA-256: `059C313352892718258A120B87BDC6FC7C23CE67181084ABE14F86F204F5DDDB`.
- The player launched as `Game04-VirtualHand`. Its ready-screen screenshot is `r24-windows-player-launch.png` (`349,646` bytes; SHA-256 `9FCE18611C86DA21C3536FC8FFDE9CF9F3EAF6BDA67B457883EA1D7FA391DDB9`). The UI Screenshot button saved the original in `C:/Users/Ait/AppData/LocalLow/DefaultCompany/Game04-VirtualHand/DexterousInputLab/`.
- The launched player's `Player.log` contained no lines matching `error`, `exception`, or `failed` at capture time.
- This screenshot verifies the initial built executable opens the lab scene and presents the interactive controls. Standalone spatial keyboard and piano input were later captured in the Fine-control rebuild below. Successful manual two-finger, two-target input remains evidenced by `r24-manual-two-finger-two-target.json` and its matching PNG.
- `ProjectSettings/EditorBuildSettings.asset` was left unchanged. Unity temporarily added an OpenXR loader to `ProjectSettings/ProjectSettings.asset` during the build; that shared setting was restored exactly to the initial committed content afterward and has no remaining Git diff. The lab is built explicitly by the task-owned menu entry instead of being added to the shared project's default build-scene list.
- The built player is outside the repository/worktree and is not part of the Git commit.

## Fine-control rebuild and standalone contact run

- Rebuilt with the 1 mm wrist-position and 0.01 finger-curl/spread step controls. Unity reported total player size `98,690,353` bytes.
- Executable: `C:/Users/Ait/Desktop/Neuralife-R24-build-20261208/DexterousInputLab_FineControls_20261208_0318.exe` (`666,624` bytes). The generic Windows launcher hash remains `059C313352892718258A120B87BDC6FC7C23CE67181084ABE14F86F204F5DDDB`; the changed task assembly `Neuralife.VirtualHand.ContactGrasp.dll` is `99,840` bytes, SHA-256 `71EF612075CD23D9ED5F0F115D055AAFDD4E20EF8E7DC31F8092B93B65C47D69`.
- In the standalone process, `Left.Middle` spatially contacted D, held the accepted episode, and lifted through the release threshold. The export contains one accepted/applied Down and one accepted Up, a 132.269 s held interval, final text `d` against reference `d`, CER 0, and zero active episodes at export. See `r24-standalone-keyboard-runtime.md`, `r24-standalone-keyboard-down-held-up.json`, `r24-standalone-keyboard-held.png`, and `r24-standalone-keyboard-released.png`.
- WPM is exported as available (0.0302) but is not a performance result because this trial includes manual pose calibration and a long hold. The run is software replay only (`measured_device_input=false`). The executable, `_Data` directory, and raw export source remain outside the repository; evidence copies are in Git.
- The same player also produced two spatial D5 NoteOn events from `Left.Middle`, with one epoch-transition cancellation and one complete 16.349 s NoteOff. Export: `r24-standalone-piano-D5-contact.json`; active/released screenshots: `r24-standalone-piano-D5-held.png` and `r24-standalone-piano-D5-released.png`. The 127.097 s onset interval includes manual calibration/debugging and is not a repeat-speed result. Piano input provenance remains `software_replay`, `measured=false`.

## Compact keyboard UI capture

- Captured from the standalone Fine-controls player at `2026-12-07T20:48:17.155Z`; archived as `r24-standalone-compact-keyboard-ui.png` (`329,816` bytes; SHA-256 `2002E2F40C80EB355FADB6062F963D21DBBCAEE357503E80B345312FE5EEFB70`).
- Shows keyboard mode with both Elena hands, per-hand finger controls, the text/reference area, and the compact default view with the diagnostics panel collapsed. At capture the reference was `Ab` and output text was empty. This is UI evidence only and does not evidence accepted input.

## Paired standalone keyboard Down/Held/Up recheck (2026-12-08)

- A fresh standalone trial used the reference `d`. `Left.Middle` spatially contacted target D; the raw trace records one accepted/applied Down and one accepted Up in the same episode. The final text is `d`, CER is 0, refusals are 0, concurrent episodes peaked at 1, and active episodes were 0 at export.
- The held interval was 19.920 s; total trial time was 49.483 s. WPM is not a performance result because the run included manual pose calibration and UI capture.
- Provenance is `software_replay_slider_control` / `replay`; `measured_device_input=false` and `automatic_assistance_participated=false`. This is software-controlled spatial input evidence, not measured device motion or a human-performance result.
- Export: `r24-standalone-keyboard-software-replay-down-held-up.json` (1,261,201 bytes; SHA-256 `7A262F15B867461C7F41117ACEAAB525DF03F1FB01F5FD53BED7E6DDE90A62C9`). The paired held and released screenshots are `r24-standalone-keyboard-software-replay-held.png` (390,584 bytes; SHA-256 `37C532581B3FD0DD9AE71883BEB0104C5D4897E21F7E7F3553F8BBBAA50107C8`) and `r24-standalone-keyboard-software-replay-released.png` (389,949 bytes; SHA-256 `C46AB75854A9F15C5B75E54BA7E490A5D2258C5C164073A4A4FFC730C1151348`).

## Standalone Shift+D combination recheck (2026-12-08)

- In the standalone keyboard, `Right.Thumb` pressed and held Shift; `Left.Middle` pressed D 17.184 s later. The letter was released after 21.105 s while Shift remained held, then Shift was released. The two accepted episodes overlapped; `max_concurrent_episodes=2`, and export had 0 active episodes.
- Both Down events were accepted and applied, both Up events were accepted, and there were 0 refusals. The final text and reference are `D`; CER is 0. One `Shift:LongPressFired` event reflects the 47.282 s Shift hold. `concurrent_input_frames=0` because the two Down events were not admitted on the same epoch/revision; this run shows a modifier chord with overlapping episodes, not simultaneous letter-key onsets.
- The trial took 136.005 s and exported WPM 0.0882. WPM is not a performance result because the trial includes manual pose calibration and long holds.
- Provenance is `software_replay_slider_control` / `replay`; `measured_device_input=false` and `automatic_assistance_participated=false`. This is software spatial-input evidence, not measured device movement or a human-performance result.
- Export: `r24-standalone-keyboard-software-replay-shift-d.json` (4,360,004 bytes; SHA-256 `42983C91A2FF671F09A89C8FF181747FC6D21E38565FBE7277A8A49239F57CFC`). Paired held and released screenshots: `r24-standalone-keyboard-software-replay-shift-d-held.png` (373,590 bytes; SHA-256 `2072BC3F9AC6F20931EA33D3120626D43C2BD20A8FB15127A0FF3BEC8413281E`) and `r24-standalone-keyboard-software-replay-shift-d-released.png` (379,091 bytes; SHA-256 `42BBCA6C70D7AB5DE5266AA13D86BC93182DECA4202FD29FE98FB21E4BDCFE50`).
