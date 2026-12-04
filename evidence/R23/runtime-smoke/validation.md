# R23 saved-scene player validation

## Build

- Unity 2022.3.62f3c1 built the current saved lab scene with `UpperLimbLabBuilder.BuildWindowsPlayerFromSavedScene`.
- The build entry does not call the scene generator, so it does not rewrite or save the already-authored lab scene. `NEURALIFE_UPPER_LIMB_BUILD_DIR` selected a fresh output directory and preserved the earlier player build.
- BuildPipeline completed successfully. The Windows player build size was 107,831,501 bytes. Unity logged that its licensing access token was unavailable for an update, but this did not prevent the build.

## Standalone runtime smoke

The player ran with `-upper-limb-motion-smoke -upper-limb-screenshot`. The machine-readable result passed and recorded:

- Bilateral Host input accepted; both joint targets reached and both spatial goals settled.
- v2 body/world geometry and twenty hand channels recorded; input provenance remained `SIMULATED` with no measured-input claim.
- Collision proxies evaluated on both sides without penetration.
- Hand-only input was accepted independently while arm motion was paused.
- Solver elbow-pole residuals were 2.480 mm left and 24.372 mm right; the existing right-side `BestEffort` and ROM trade-off remain documented in R22.

The saved trace contains 74 `upper_limb_motion_frame` records and 2 control events. Each side recorded 35 `Clear` and 2 `Contact` frames, with no `Penetration` frame. Contact remains a proxy classification, not physical contact validation.

The panel was clicked closed in the standalone player; the compact “显示控制面板” affordance remained visible while the avatar was unobscured. Reopening restored the full controls. The open-panel player capture and the standalone smoke trace are included here.

## Scope

This run validates the software player and its simulation path. It does not validate live sensors, physical contact or grasping, human movement, or clinical outcomes. Physical object tasks remain gated by the current `EXT-FREE-HAND-SANDBOX` blocker.

## Artifacts

- `player-build.log`
- `player-runtime.log`
- `saved-scene-motion-smoke.json`
- `saved-scene-motion-trace.ndjson`
- `saved-scene-panel-open.png`
