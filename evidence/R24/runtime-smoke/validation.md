# R24 compact-startup player validation

## Build and startup

- Unity 2022.3.62f3c1 built the saved UpperLimbLab scene through `BuildWindowsPlayerFromSavedScene` at 107,831,501 bytes.
- The control panel now starts collapsed. The runtime screenshot shows the avatar unobscured with the “显示控制面板” button available at the upper left.
- In the standalone player, the panel was opened to confirm controls remained available, then collapsed again to restore the compact view.

## Motion smoke

The `-upper-limb-motion-smoke -upper-limb-screenshot` run passed. Both Host inputs were accepted, joint and spatial goals settled, v2 geometry and twenty hand channels were recorded, collision proxies were evaluated without penetration, and hand-only input remained independent. Provenance stayed `SIMULATED`; the run does not represent sensor measurement.

The trace contains 76 motion frames and 2 control events. Each side recorded 36 `Clear` and 2 `Contact` frames, with no `Penetration` frame. Contact is a geometric proxy result, not physical collision validation.

## Scope

This is software simulation evidence only. It does not validate live devices, physical grasping, human movement, or clinical outcomes. Physical object tasks remain gated by `EXT-FREE-HAND-SANDBOX`.

## Artifacts

- `player-build.log`
- `player-runtime.log`
- `motion-smoke.json`
- `motion-trace.ndjson`
- `panel-default-player.png`
