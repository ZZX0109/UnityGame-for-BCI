# Neuralife Upper Limb Core

This Unity package owns the shared upper-limb math and contracts used by Neuralife projects:

- SeatedHandSide and the existing two-bone SeatedArmSolver
- joint-space FK/IK, coordinate frames, limits, and continuity types
- anatomical landmark frames and shoulder/elbow/forearm/wrist mapping
- geometric collision-path evaluation

Game-specific MonoBehaviour adapters, input providers, skeleton bindings, and virtual-hand routing remain in each Unity project. They consume this package and remain the only writers for their project's authored rig.

All lengths in the core are metres. Joint angles and calibration provenance are explicit in the existing API. Presentation-only geometry defaults are not measurements; synthetic test fixtures are not anatomical or clinical validation.