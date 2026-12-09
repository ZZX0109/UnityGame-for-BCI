# Game04 current R2 bilateral arm collision validation

## Scope and provenance

This smoke exercises only the bilateral arm controller and its geometric arm/trunk proxies. `trunkMode` is `FixedReference`; all recorded body-anchor displacement is `0 m`. The source provenance in the trace is `Simulated`. Capsule-proxy results are not Unity physics contact or real tissue contact.

## Build and run

- Game04 isolated prototype worktree base HEAD: `1369549cc5722f6937110519369be06ede48e3c8`.
- Unity: `2022.3.62f3c1`.
- Built the saved `NeuralifeUpperLimbLab` scene with `UpperLimbLabBuilder.BuildWindowsPlayerFromSavedScene`; build exited `0`, BuildReport size `107,947,567` bytes.
- Shared package version: `com.neuralife.upper-limb-core 0.3.0`.
- Source file hashes for the built working tree are in `SOURCE-SHA256SUMS.txt`.

## Runtime result

The standalone player accepted an in-ROM left-arm target: shoulder flexion `-45 deg`, abduction `-20 deg`, rotation `-45 deg`, and elbow flexion `108.75 deg`. The requested path had a geometric proxy minimum clearance of `-0.0609863 m`. The controller emitted `CollisionMotionLimited` for the left arm before penetration; the guard was available and the output changed.

The smoke inspected two post-command bilateral frame pairs and captured the later pair in the trace. The JSON reports final left/right revisions `310/310`; both statuses were `Contact` within the configured `5 mm` tolerance. Final clearances were `-0.0050000 m` left and `-0.0009495 m` right. No checked frame reported `Penetration` or `InvalidSample`.

The completed NDJSON trace has 13 records: 12 motion frames (six per side) plus the left-side limit event. All 12 frames were `Contact`; left clearance samples progressed from `-0.001019 m` to `-0.004977 m`, while right clearance remained `-0.000950 m`. Recomputed over those recorded frames, maximum FK position residual was `1.89e-7 m`, maximum segment-length residual was `1.43e-7 m`, and body-anchor drift was `0 m`.

## Evidence files

- `game04-r2-current-collision-build.log`
- `game04-r2-current-collision-player.log`
- `upper-limb-collision-guard-smoke.json`
- `upper-limb-v5-20261208T154257033Z-f9fdd1569546488aae1f945d914bf3a7.ndjson`
- `SOURCE-SHA256SUMS.txt` and `SHA256SUMS.txt`
