# R25 collision-guard validation

## Build and tests

- Unity 2022.3.62f3c1 built the saved `NeuralifeUpperLimbLab` scene through `BuildWindowsPlayerFromSavedScene`; the player build size was 107,968,629 bytes.
- `Neuralife.VirtualHand.Tests.UpperLimbCoreTests`: 23 passed, 0 failed. The added tests verify stopping at the first unsafe sampled interval and returning zero progress for an unsafe start or invalid path.

## Standalone motion smoke

The `-upper-limb-motion-smoke` run passed. Both Host inputs were accepted, bilateral joint targets and spatial goals settled, v2 geometry and hand channels were recorded, the capsule proxy was evaluated without penetration, and hand-only input remained independent. Provenance was `SIMULATED`; no sensor measurement is claimed.

The trace contains 127 motion frames and 2 control events. The left side recorded 59 `Clear` and 5 `Contact` frames; the right side recorded 58 `Clear` and 5 `Contact` frames. There were no `Penetration` or `InvalidSample` frames. The two control events were pause and resume.

This smoke exercises normal bilateral motion through the guarded controller. The focused tests cover first-unsafe-sample selection; this run did not inject a deliberately unsafe collision target. Capsule checks remain geometric estimates and do not replace physics collision or clinical validation.

## Artifacts

- `../R25-collision-guard-editmode.xml` and `../R25-collision-guard-editmode.log`
- `../R25-collision-guard-player-build.log`
- `player-runtime.log`
- `motion-smoke.json`
- `motion-trace.ndjson`
