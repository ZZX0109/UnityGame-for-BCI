# Neuralife Upper Limb Core

This Unity package is the shared upper-limb kinematics and runtime layer for Neuralife projects.

It owns:

- `SeatedHandSide` and the existing two-bone `SeatedArmSolver`.
- Joint-space FK/IK, coordinate frames, ROM data types, and continuity-aware motion planning.
- Anatomical landmark frames and shoulder/elbow/forearm/wrist mapping.
- Geometric collision-path evaluation and motion guards.
- `UpperLimbBilateralMotionGuard` for synchronized left/right joint-path sampling and safe-fraction selection.
- `UpperLimbRuntime` source-frame lifecycle: canonical frame validation, independent left/right watermarks, source and epoch transitions, silence detection, tracking recovery, and structured receipts.

`UpperLimbRuntime` asks a consumer callback to admit a joint target against its bound rig and ROM. It does not discover scenes or write avatar bones. Each Unity project keeps its existing `FullBodyPoseController` as the authoritative skeleton writer, its device callbacks as input adapters, and its existing hand provider/retargeter as the single hand-control route.

The runtime source-frame API and paired collision-aware path stepping are shared orchestration layers. Wrist-target command ownership and the generic actual-rig port remain consumer-owned; this package version must not be treated as completion of the full B7 runtime.

All lengths are metres. Joint angles and calibration provenance are explicit. Presentation-only geometry defaults are not measurements; synthetic test fixtures are not anatomical or clinical validation.
