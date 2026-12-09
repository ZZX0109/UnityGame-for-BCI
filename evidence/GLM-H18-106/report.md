# GLM-H18-106 — Unity synthetic dexterous-hand retargeting (simulated)

## What was delivered

- `SyntheticDexterousProfile.cs` — strict, versioned parser for the
  DS-H18-102 synthetic profile schema
  (`neuralife.virtual-hand.synthetic-dexterous-profile/1.0.0`) plus a
  minimal strict JSON reader. No silent field/axis defaults; every
  missing/malformed/non-finite value is a typed refusal. A real robot
  profile (`synthetic != true`) is refused `UNAPPROVED_ROBOT_PROFILE`.
- `SyntheticDexterousRetargeter.cs` — bounded deterministic simulated
  retargeting: per-joint limit projection with residual and violation
  counting, three immutable lanes (input / inferred_target /
  final_simulated_output), computed staleness (STALE_AFTER_S=0.25)
  plus the frozen fixture's explicit stale/unreachable exemplar flags,
  non-monotone refusal, contact identity preservation with typed
  CONTACT_MAP_MISMATCH, deterministic order-independent trajectory
  export (`simulated_only=true`, `real_device_claim=false`, no
  hardware actuator endpoint).
- 15 frozen DS-H18-102 fixtures imported verbatim under
  `evidence/GLM-H18-106/fixtures/` and driven through the public
  `EvaluateTrajectory`/`ExportTrajectory` seams — all expected
  contracts hold (13 scored/refused documents + 2 profile-raise
  cases).
- `parity.json` — per-case expected contract table.
- `simulated-trajectory.json` — deterministic three-lane export sample.

## Parity vs DS-H18-102

Refusal codes, lane structure, limit-projection arithmetic, staleness
arithmetic and contact-identity semantics are one-for-one with
`retargeting_benchmark.py@6a6d15e3`. Two deliberate Unity-side
differences, both documented in code:

1. Reachability: the Python side certifies declared tip-space targets
   through the accepted `constrained_ik` module. Unity has no
   authorized C# certifier, so declared tip targets are refused
   `UNREACHABLE_TARGET` instead of solved (fail-closed); the frozen
   fixture marks its unreachable exemplar with an explicit flag, which
   the simulator honours.
2. Order independence: identical to the benchmark — rows are sorted by
   frame_id; repeating the run is byte-identical. Reversing the
   trajectory clock is an input change (a typed refusal by design),
   not an equivalent arrangement.

## Limits (explicit)

- Software simulation interface only: no hardware actuator commands,
  no robot connection, no device claims.
- No patient measurement and no clinical claim anywhere in the
  payload; provenance lanes keep measurement, INFERENCE target and
  SIMULATED_FINAL strictly separate.

## Test results

- `results-r4.xml` / `results-r4.json`: 13/13 EditMode tests green
  (Unity 2022.3.62f3c1 batchmode), covering fixture parity,
  determinism, simulation-only export boundary, the R-key regression
  and typed refusals.
