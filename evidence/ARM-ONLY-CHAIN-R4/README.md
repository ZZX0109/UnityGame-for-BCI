# Neuralife arm-only chain audit R4: Game04

## Scope and rig finding

This R4 audit is limited to the bilateral arm chain, from the shoulder girdle and clavicle through the hands. The torso and `bodySpace` remain fixed reference anchors; this work does not generate torso, leg, or full-body motion. The Game04 arm-only skinned mesh retains the source bone list and skinning data. Its bound bones include `clavicle_l` and `clavicle_r`; `FullBodyPoseController` resolves each clavicle through the upper-arm parent and reports clavicle articulation support on both sides. The bound renderer has no independent scapula-like bone, so the system exposes no scapula motion channel and does not move the upper-arm root to imitate one.

The fixture enables bare bilateral arm skin and Elena hands only. Sleeve/clothing materials and body-part renderers are absent from the visible set; the full-body animator and unrelated full-body control components are disabled. Exactly one existing `FullBodyPoseController` remains as the bone writer.

## Verification

Unity 2022.3.62f3c1, isolated Game04 prototype worktree at base HEAD `1369549cc5722f6937110519369be06ede48e3c8`.

| PlayMode test | Result |
| --- | --- |
| `UpperLimbArmOnlyPrefabPlayModeTests` (bare arms, ten-channel writer/readback, continuity, input pair, loss/recovery) | 6/6 passed |
| `ArmOnlyPrefab_ReportsClaviclesAndDoesNotInventScapulaBones` | 1/1 passed |

The 40 per-channel samples cover left and right shoulder flexion, abduction, rotation, elbow flexion, forearm pronation, wrist flexion/deviation, and clavicle protraction/elevation/axial rotation. Maximum joint-angle residual and FK rotation residual were `0 deg`; maximum segment-length residual was `1.64e-7 m`; opposite-arm drift and body-anchor drift were `0`.

The 42-frame continuity trace measured maximum wrist FK residual `2.81e-7 m`, segment-length residual `2.24e-7 m`, elbow interior angle `150 deg`, maximum wrist step `0.0104144 m`, and body-anchor drift `0`.

## Current R2 standalone collision-guard verification

Built and ran the saved Game04 lab scene from isolated prototype worktree HEAD `1369549cc5722f6937110519369be06ede48e3c8`, with the current adapter and shared-package source recorded in the R2 source SHA manifest. The shared package is pinned to `0.3.0`; the Unity BuildReport size was `107,947,567` bytes. The controller uses `FixedReference`; the torso/body anchor displacement in the captured arm frames is `0 m`.

The runtime smoke accepted an in-ROM left-arm target (`shoulder flexion=-45 deg`, `abduction=-20 deg`, `rotation=-45 deg`, `elbow flexion=108.75 deg`). Its geometric proxy path requested `-0.060986 m` minimum clearance. The controller emitted `CollisionMotionLimited` before penetration; the guard remained available, and the smoke checked two post-command bilateral frame pairs, including a persisted post-limit pair at revisions `310/310`. Both final frame statuses were `Contact` within the configured `5 mm` tolerance (`-5.000 mm` left, `-0.950 mm` right), with no `Penetration` or `InvalidSample`. The output changed and the smoke reported `passed=true`.

The completed NDJSON contains 13 records: six motion frames per side plus one left-side limiting event. Provenance is `Simulated`; all recorded frames were `Contact`. After the limit event, left clearance samples progressed from `-1.019 mm` to `-4.977 mm`; right clearance remained `-0.950 mm`. Recomputed from the recorded body-space joint landmarks, maximum FK position residual was `1.89e-7 m`, maximum segment-length residual was `1.43e-7 m`, and body-anchor drift was `0 m`. This is geometric capsule-proxy evidence only; it does not represent Unity physics contact or real tissue contact.

- [Current R2 validation details and files](../R2-CURRENT-COLLISION-R2/validation.md)
- Build, player, smoke JSON, and NDJSON hashes are listed in `../R2-CURRENT-COLLISION-R2/SHA256SUMS.txt`.

## Earlier archived collision references

R25/R26 remain historical records from before the current R2 source revision. R25 recorded 23/23 EditMode tests and a 127-frame normal-motion smoke without `Penetration` or `InvalidSample` frames; that smoke did not inject an unsafe target. R26 reported a requested proxy clearance of `-61.26 mm`, followed by non-penetrating Contact frames. These are superseded by the current-source runtime smoke above.

- [R25 validation](../R25-collision-guard-runtime/validation.md)
- [R26 validation](../R26-collision-guard-smoke/validation.md)

## Evidence files

- `game04-arm-only-chain-playmode.xml/.log`
- `game04-shoulder-girdle-audit-playmode.xml/.log`
- `game04-shoulder-girdle-bone-audit.json`
- Detailed per-channel output: `../ARM-ONLY-R3/game04-independent-joint-channel-readback.json`
- Arm-only writer output: `../ARM-ONLY-R3/game04-arm-only-shoulder-cut-runtime.json`
- Continuity trace: `../ARM-ONLY-R3/game04-wrist-arm-continuity-runtime.json`
- Current R2 collision verification: `../R2-CURRENT-COLLISION-R2/validation.md`
- `SOURCE-SHA256SUMS.txt` and `SHA256SUMS.txt`

All measurements are Unity software-simulated prefab bone readback, not data from physical sensors, patients, or clinical trials.
