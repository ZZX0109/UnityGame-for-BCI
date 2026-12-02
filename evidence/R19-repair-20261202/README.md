# R19 gate-closure repair

This corrective evidence closes two independently detected gaps in the accepted
R19 replay package. It remains Unity simulation driven by deterministic replay;
it is not device, participant, force-sensor, biomechanical, or clinical data.

## Corrections

1. `FingerContactStateMachine` now emits the frozen `Contact` state mirror when
   an exit-pending contact re-enters the confirmed zone and emits `Held`.
   Previously that one branch emitted only `Held`.
2. `MassFrictionComparison` still performs the required full tracking/physics
   reset between profiles, but `PhysicalGraspLabDriver` archives the completed
   low-profile contact and executor sessions before reset and combines them with
   the high-profile session at export. The reset is refused while a physical
   binding is active, so archiving cannot hide a missing authorized release.
3. The physical driver now owns all three sibling exports (`.ndjson`,
   `.contacts.ndjson`, `.executor.ndjson`) so one export cannot overwrite the
   combined contact stream with only the latest session.

No second contact state machine, coordinator, ownership authority, input route,
hand driver, IK/FK system, or physical constraint implementation was added.

## Fresh checks

| Check | Result | Receipt |
| --- | --- | --- |
| Frozen contact differential contract | 12/12 passed | `contact-differential.xml` |
| R19 EditMode | 13/13 passed | `r19-editmode.xml` |
| R19 PlayMode | 9/9 passed | `r19-playmode.xml` |
| H08 audit of final contact traces | 12 streams, 2,163 events, 0 issues | `r19-contact-audit.json` |
| Low/high mass-friction three-stream closure | passed | `mass-friction-closure.json` |

The committed scenario generator was also run repeatedly. All repeated runs
passed the same functional assertions and contact grammar. Raw NDJSON is not
claimed to be byte-identical across Unity processes: `decision_time` is the
Host-owned monotonic runtime clock, and a small number of PhysX/contact floating
values vary between runs. Identity, lifecycle, terminal, ownership, scenario
outcome, coordinate semantics, and gate results remain stable. See
`determinism-scope.json`.
