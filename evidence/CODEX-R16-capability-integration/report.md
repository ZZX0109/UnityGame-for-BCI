# CODEX R16 capability integration

## Baseline and scope

- Baseline: R15 `8c053ab35a42084256a94043bf806e0ed0a7a2d9`.
- Branch: `codex/virtual-hand-cycle01-r16-capability`.
- Integrated only independently reviewed task commits:
  - GLM-H02-022: `d4454bc` + rework `31d8770`.
  - GLM-H11-020: `5f8c78d`.
  - GLM-H09-151: `4e49b80` + `c01b790` + rework `816e1d6`.
- Existing R15 control ownership was preserved. `HandInputRouter`,
  `HandRigDriver`, `FingerContactStateMachine` and
  `BimanualGraspCoordinator` are unchanged, and no second
  `HandSourceAuthorityHost` exists.

## New executable capability

1. `JointCommandComposer` combines sparse per-joint command layers by
   declared authority and masks, rejects ambiguous source identities and
   unsupported/out-of-contract commands, then applies ROM, velocity and
   acceleration limits.
2. `BimanualCoordinator` consumes the accepted H08 per-finger event stream as
   an ordering/termination validator. It keeps hand, finger and object IDs,
   handles loss/cancel without stealing object ownership from the R13
   `BimanualGraspCoordinator`, and avoids duplicate terminal events.
3. `GraspLab` adds a runnable diagnostic scene with sphere, cylinder and block
   fixtures; authored pinch, tripod, lateral and power targets; stable
   object-local metric data; and correct inverse-transpose normal transforms
   under non-uniform scale.

This extends R15 from a bimanual 40-channel joint-freedom demonstration to an
integration baseline that also has safe multi-source joint-command
composition, bimanual contact-stream coordination, and reusable grasp-target
geometry. It is still a software/synthetic lab: there is no live hand-tracking
device, force measurement, patient trial or clinical claim.

## Verification

Unity 2022.3.62f3c1, Windows, graphics-enabled hidden batch mode:

| Gate | Result | Receipt |
|---|---:|---|
| Full EditMode | 471/471 PASS, exit 0 | `evidence/CODEX-R16-editmode-gpu.xml` |
| Full PlayMode | 81/81 PASS, exit 0 | `evidence/CODEX-R16-playmode.xml` |

The first headless (`-nographics`) EditMode run produced the known
`AvatarBlueOutlineRenderTests` pixel mismatch because that test requires a
graphics device. The same test passed 1/1 and the full EditMode suite passed
471/471 in graphics-enabled batch mode. No product code was changed to hide
the environment mismatch.

Test growth relative to R15: +55 EditMode tests (21 joint-composer, 14
bimanual-coordinator and 20 Grasp Lab geometry tests). PlayMode remained 81
tests with zero regressions.
