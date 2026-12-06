# CODEX-H12-005 keyboard metrics checkpoint R1

## Baseline and scope

- R20 baseline: `a0fb6473cadd44de2255b57c502783893540dea2`.
- Local parent checkpoint: `14cb0b08141f6415b7dbf399cb7f1d67957c86fa`.
- Worktree: `VH72-dev-20261206/codex-h12-005`, branch `agent/codex-h12-005-dexterous-input-lab-20261206`.
- Blackboard snapshot read for this work: v3259, SHA-256 `4B3FA39CF7E0D4D35D66E515FDF7FA397255B2EB75AE75E12E8FE7C1110D5212`; `CODEX-H12-005` is `BLOCKED` and the formal scheduler is `SAFE_STOP`.
- Source changes are limited to `Assets/VirtualHand/Scripts/H12/DexterousInputLabBridge.cs` and `Assets/VirtualHand/Tests/CODEXH12005ConsumerTests.cs`, with evidence under this task's evidence directory. No shared Host/Router/driver/FSM, scene, prefab, H12-020-owned path, or production branch changed.

## Metric export

`DexterousInputLabBridge.ExportTrace` now exports values, explicit numerators/denominators, and per-metric status codes:

- CER uses edit distance divided by reference character count. Missing and empty references have separate unavailable statuses.
- WPM uses committed output characters and elapsed seconds (`characters * 12 / seconds`). Non-finite and non-positive clocks have separate unavailable statuses.
- KSPC uses applied key Down events plus applied Backspace long-press and auto-repeat events, divided by committed output characters. A zero-character output is typed unavailable, with its zero denominator retained in the export.

The runtime-generated `Keyboard-metrics-example.synthetic.json` records a known answer: reference/output `a`, elapsed 6 s, CER 0, WPM 2, and KSPC 7 (five applied Down activations plus two applied Backspace repeat firings, divided by one committed character). It labels inferred contact and software Replay provenance, and `measured:false`.

## Targeted validation

Final verification used Unity 2022.3.62f3c1, EditMode filter `CODEXH12005ConsumerTests`: **8 passed, 0 failed, 0 skipped; Unity process exit code 0**. XML and log: `EditMode-metrics-r4.xml` and `unity-editmode-metrics-r4.log`.

SHA-256: XML `BC414D5FA5CC1DDB77C9D7A1AB8CA0669026039940F0DC979C0B574BE3228BF1`; log `2A59065F48DEEC9E39855333FC08C446AE49D32E2D17232CC4A909CC247B40B3`; synthetic trace `D1DC501BD052BD1ECFB267A733E952168FBD0317DF0434DABDA9A025B233FCE1`.

Two earlier test expectation failures were kept as a trace of test correction, not hidden as passing runs:

- R1: 7/8. The fixture supplied three letters, then Backspace Down, long-press firing, and auto-repeat deleted all three. The fixture was extended to retain one committed character for KSPC.
- R2: 7/8. The fixture expected uppercase without Shift. It now uses the bridge's actual lowercase output `a` as both reference and result.
- R3: 8/8, Unity XML passed.
- R4: 8/8, Unity process was awaited and reported exit code 0.

The final XML additionally covers existing piano timing/cancellation and H12-103 function-key/repeat consumer checks. This is software-only synthetic evidence. It does not establish saved-scene free-input acceptance, device input, human performance, or rehabilitation outcomes.

## Remaining gate

The saved DexterousInputLab scene still cannot obtain Host-authorized contact frames from the software Replay pose source. No authority bypass was added. This metrics checkpoint does not unblock free keyboard/piano operation or the task's saved-scene acceptance. No formal cycle was started, and no Blackboard status, REVIEW_PENDING submission, push, or merge was made.
