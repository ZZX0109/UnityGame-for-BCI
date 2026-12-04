# GLM-H12-106 Codex review — 2026-12-04

Reviewed GLM commit `4036a268ed965a097f50afb2f4fb045464cf9692` against the frozen v1 task specification and prior rework findings.

## Verified

- The identity table now returns a defensive clone; the idle sentinel cannot be admitted as an episode; a matching cancelled Up releases the hold and increments the cancel counter.
- GLM targeted receipt `rework2.xml` reports 16/16 EditMode tests passed. Codex independently reran the same filter on Unity 2022.3.62f3c1 after the small corrections below; `codex-targeted-20261204.xml` reports 16/16 passed, 0 failed, 0 skipped. The first Codex invocation included `-quit`, exited 0 without a test result, and is **not** counted as a test run. The second invocation omitted `-quit` and produced the attached XML, but Unity did not terminate after test completion; Codex stopped that lingering process at 09:31 +08. The independent run has a passing test-result XML but **no successful process-exit receipt**.
- Codex corrected the public `MinValidEpisodeId` constant from `long.MinValue + 1` to `1`, matching the actual validator and the non-positive rejection test. Codex also repaired the malformed `results.json` array close and updated its date. `python -m json.tool` passes.

## Remaining acceptance gaps

1. The v1 specification requires consuming canonical per-finger frames with distal joint IDs 6/11/16/21/26 and provenance. `FingertipKeyboardIngress.HandleContactDown` currently takes a preselected `FingertipIdentity` and board-local `Vector3`; it does not extract those joints or validate source epoch. Existing tests feed synthetic `Probe(char)` positions.
2. The specification requires feeding the accepted `KeyboardContactIngress` / `TenFingerInputArbiter` consumer interfaces. This class creates a private `KeyboardTextBuffer` and is not called by an active production ingress or arbiter. The tests demonstrate the new class in isolation.
3. The acceptance requires space **and function keys** across all ten fingertips. The implementation handles letters and thumb space but has no function-key path or test.

The three prior rework defects are fixed, but the task as specified remains **REWORK** until the frame-to-ingress path, accepted consumer integration, and function-key behavior are implemented and independently tested. Do not label this as live device or patient input.
