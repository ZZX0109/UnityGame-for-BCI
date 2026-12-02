# CODEX-H08-003 independent contact differential gate

Generated: 2026-12-02T15:33:35+08:00

## Scope and provenance

- Branch: `codex/h08-contact-differential-r19`
- Baseline: `7f20dc4b0a6f21b429d3d7a3f2ec8a5825788f7a`
- Task specification: `CODEX-H08-003.v1`, SHA-256
  `28b00e7ef9723cb43ab189dfeb8b70b541a4a52606095ee5125a46c59f695e49`
- Inputs are existing synthetic/replay JSON and NDJSON evidence. No Unity runtime,
  DeepSeek oracle, device data, participant data, or clinical data was modified.

The gate normalizes declared contact fields, preserves source order (including
same-timestamp order), compares event/terminal/object/truth semantics, compares
geometry only when both coordinate frames are declared and equal, validates the
accepted Down/Contact, Held/Contact, Up/Cancel grammar, and emits a deterministic
shortest failing prefix for differential failures. Malformed or non-finite input
is refused rather than silently coerced.

## Independent results

### Frozen paired trace

The accepted Unity trace and frozen DeepSeek trace contain seven events each.
Both full and edge comparisons pass with zero divergences:

- DeepSeek input SHA-256:
  `a6a48e7f1649d14490e1cd0647e10104fd10c555561ec4aee666a6a10c2028fa`
- Unity input SHA-256:
  `432d3901c9a07a030efb072287a5a15498e8042bfdfb3a9d4650885f3a568d8a`
- Receipts: `accepted-full.json`, `accepted-edge.json`

The older, known-divergent GLM trace is rejected. Its deterministic minimal
counterexample has prefix length 1 and exposes the first Contact-vs-Down,
timestamp, and truth-grade mismatches. See `legacy-counterexample.json`.

### Actual R19 contact streams

The audit consumed all 12 `evidence/R19/traces/*.contacts.ndjson` files and 2,055
contact events. Eleven streams have no grammar issue. The zero-event
`InsufficientContactRefusal` contact stream is retained as a valid refusal trace,
not treated as missing evidence.

`MassFrictionComparison.contacts.ndjson` fails with three
`missing_contact_mirror` issues at normalized indices 16, 17, and 18. These map
to raw event sequences 2033, 2034, and 2035 at decision time 37.8230131 s:

| sequence | hand | finger | object | event | following event |
| ---: | --- | --- | ---: | --- | --- |
| 2033 | left | middle | 202 | Held | 2034 left/ring Held |
| 2034 | left | ring | 202 | Held | 2035 left/little Held |
| 2035 | left | little | 202 | Held | 2036 left/thumb Down |

None has the required matching Contact mirror. The machine-readable result is
`r19-contact-audit.json` and intentionally exits 1.

This is a gate failure, not a test-harness failure. The comparator and mutation
suite pass, but current R19 evidence must remain **REWORK** until the three events
are explained or regenerated without changing this independent gate to fit the
implementation. The R19 evidence also has no paired DeepSeek output for the same
12 scenarios, so the successful seven-event frozen pair must not be generalized
into an end-to-end R19 parity claim.

## Reproduction

From the repository root:

```powershell
python -m unittest tests.virtual_hand.test_compare_contact_traces -v
# 12 tests, exit 0

python Tools/virtual_hand/compare_contact_traces.py compare `
  --expected Assets/VirtualHand/Tests/DifferentialFixtures/CODEX-H08-002-ds-trace.json `
  --actual Assets/VirtualHand/evidence/GLM-H08-023-unity-trace-press-hold-release.json `
  --output evidence/CODEX-H08-003/accepted-full.json
# exit 0

python Tools/virtual_hand/compare_contact_traces.py compare --edge-only `
  --expected Assets/VirtualHand/Tests/DifferentialFixtures/CODEX-H08-002-ds-trace.json `
  --actual Assets/VirtualHand/evidence/GLM-H08-023-unity-trace-press-hold-release.json `
  --output evidence/CODEX-H08-003/accepted-edge.json
# exit 0

python Tools/virtual_hand/compare_contact_traces.py compare `
  --expected Assets/VirtualHand/Tests/DifferentialFixtures/CODEX-H08-002-ds-trace.json `
  --actual Assets/VirtualHand/Tests/DifferentialFixtures/CODEX-H08-002-glm-trace.json `
  --output evidence/CODEX-H08-003/legacy-counterexample.json
# expected gate rejection: exit 1

python Tools/virtual_hand/compare_contact_traces.py audit-r19 `
  --trace-dir evidence/R19/traces `
  --output evidence/CODEX-H08-003/r19-contact-audit.json
# expected current R19 gate rejection: exit 1
```

No third-party dependency is required.
