# R24 user-driven space keyboard runtime evidence

- Captured: 2026-12-08 local time, Unity 2022.3.62f3c1 Play Mode in the isolated R24 worktree.
- Trial: `CODEX-H12-005`, Keyboard / FirstPerson, reference `ds`, ended and exported.
- Path exercised: existing XR pose provider/router -> shared `VirtualHandHost` contact gate -> keyboard ingress/arbiter -> text application. Host diagnostics showed both routed hands fresh and 26/26 contact joints eligible on each hand.
- User operation: moved the left replay-hand sliders to align the actual `Left.Middle` tip to spatial target `D`, then crossed the enter threshold and moved back through the release threshold. No target-to-finger remapping was used.
- Exported keyboard result: final text `d`; one accepted Down and one accepted Up on the same episode (`Left.Middle`, target `D`, episode 365468, epoch 2, Down revision 707944). Down t=3064.6402968; Up t=3076.9363239; recorded held duration 12.2960271 s. Release accepted; active episodes at export 0.
- The export preserves candidate/accepted events, source, timestamps, epoch/revision, episode, finger identity, target, text before/after, and keyboard summary. It records CER 0.5 for reference `ds` vs `d`; WPM is not a typing-speed measure because the 1413 s trial duration includes earlier pose calibration and runtime observation time.
- Provenance limits: `software_replay_slider_control`, `contact_authority=software_replay`, `measured_device_input=false`, `automatic_assistance_participated=false`. This demonstrates spatially routed software contact only. It is not a real-device or human-movement result and does not establish Shift combinations, multi-finger concurrency, full free-text performance, piano performance, or human/rehabilitation efficacy.
- Files: `r24-user-driven-space-keyboard.png` is the Unity runtime screenshot; `r24-user-driven-space-keyboard-export.json` is the complete unmodified runtime export.
