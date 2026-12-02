# R18 Astra Contact/Grasp Development Report

## Delivered behavior

- One `BakeMesh` snapshot per Elena hand and accepted `(source_epoch,
  revision)`, reused across five fingers and all targets.
- Executable `ContactGraspLab.unity` built from the production
  `FirstPersonHands.prefab` with sphere 101, cube 202, and cylinder 303.
- Actual Elena skin geometry -> Host authorization -> existing contact FSM ->
  existing bimanual ownership -> existing preview mapper/sink.
- Pinch, Tripod, and Power are all exercised in Trace A. Mode updates arise
  from the existing coordinator as eligible fingers enter; no experiment-side
  grasp classification.
- Trace A: left attach/release; Trace B: left-to-right transfer/release; Trace C:
  tracking loss, epoch-safe separated recovery, and `ObjectSwitch` cancellation.
- Accepted palm/object observations reuse `PalmManipulationRecorder` without
  writing hand or object Transforms.

## Identity and timing

Geometry submission is admitted once per finger per `(epoch, revision)`. A
source restart can reuse a numeric revision without colliding with the previous
epoch. Malformed/non-finite input consumes that identity and cancels fail-closed.
The Host retains a separate monotonic `decision_time`; replay
`source_timestamp` remains the canonical source identity.

Replay contact is disabled by default. The lab must explicitly authorize a
non-mirrored frame whose exact `inputSource` is `replay`; replay cannot claim
`ExternalTruth`. Production device authorization remains unchanged.

## Generated data

- `ContactGraspTrace.ndjson`: 408 records in the latest final run.
- `PalmAcceptedRuntimeObservations.ndjson`: 56 accepted observations in the
  latest final run.
- Both files use deterministic invariant-culture serialization and declare
  synthetic provenance.

Latest data SHA-256 values are recorded in `DataHashes.sha256` after the final
test run.

## Verification

- Unity scene build/compile smoke: exit 0. The raw log was not committed because
  Unity includes machine/licensing identifiers; the scene subsequently loaded
  in both targeted and full PlayMode runs.
- R18 EditMode: 2/2 passed (`r18-editmode.xml`).
- R18 PlayMode end-to-end scene: 1/1 passed (`r18-playmode.xml`).
- Full PlayMode: 84/84 passed (`r17-full-playmode.xml`).
- Full EditMode: 509/510; the sole existing NullGfx outline pixel test failed
  identically on isolated retry. This is reported, not hidden; see
  `VerificationSummary.md`.

## Git

- Batch geometry + accepted palm observations: `77b3680`.
- Contact/Host/scene/test: `5291c69`.
- Fail-closed snapshot and confirmed object-switch grasp: `afac4f9`.
- Transfer pose, trace identity, and replay-lifecycle fixes: `1c15cea`.
- Initial evidence/documentation: `fef9752`.
- Mode-coverage and refreshed evidence: this file's containing commit.

## Independent review corrections

Three parallel read-only reviews were applied before delivery. They found and
closed: stale keyed snapshots after a failed Bake; batch-wide promotion of one
finger's invalid result; Transfer using a later separated object pose; default
zero/left trace identities; and replay authorization surviving component
disable. The palm accepted-observation review found no Transform-write,
identity, timing, serialization, or R17-compatibility defect.

