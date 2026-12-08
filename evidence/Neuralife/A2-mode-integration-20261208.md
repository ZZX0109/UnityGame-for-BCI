# A2 independent retargeting mode integrated into A4

## Source identity

| Item | SHA / value | Meaning |
| --- | --- | --- |
| R20 production base | `a0fb6473cadd44de2255b57c502783893540dea2` | Fixed Unity production line |
| Game03 tracking reference | `50a69610f9e31c1f588e11db49360a1c883a38ef` | Exact tracked-joint reference branch HEAD |
| A2 remote branch HEAD | `48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c` | Latest `codex/neuralife-a2-retargeting-20261207` at integration |
| A2 implementation/test commit | `2e8ae0ea651c3714a3f2a95d14b921f775239d27` | Source candidate covered by its EditMode and PlayMode XML |
| A4 integration parent | `27a86bb379330e3420fc8cc3a024e916b8a51e85` | Current branch before this selective import |
| A6 frame-trace branch | `52a57c4de0584d769f4af49e4392ad5d81111a97` | Latest A6 branch HEAD at integration |

The A2 HEAD adds only documentation after its tested implementation commit: the source, provider, focused tests and PlayMode route tests have no diff between `2e8ae0e` and `48cbfc1`.

## Integrated behavior

- `HandJointRetargeter` now exposes the existing `IndependentJointAngles` candidate alongside the legacy mapping.
- `XRHandsPoseProvider` defaults to `LegacyPerFingerCurl`. The candidate must be explicitly selected. Both paths produce one 20-value vector through the same Provider, Router, Host authorization, Composer and Driver chain.
- The candidate measures 15 separate flexion channels, four signed spread channels, and one thumb opposition proxy. It preserves the matching fallback channel when its input geometry is unavailable.
- The thumb value is estimated from the first thumb segment relative to the index metacarpal. It does not claim fingertip contact. Default modeled spread range is ±10° and still needs comparison with the actual Elena rig configuration.
- The A4 import also carries the A2 focused `HandJointRetargeterChannelTests` and candidate route PlayMode test changes. No public Host, Router, Composer, Driver, or demo controller source was edited.

## Existing A2 source-candidate verification

These results are from the exact A2 candidate code at `2e8ae0e`; they are **source-branch evidence**, not a new run on the A4 integration branch.

| Check | Result | XML SHA-256 |
| --- | ---: | --- |
| Main EditMode assembly | 664/664 passed | [`A2-editmode-main-final.xml`](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-editmode-main-final.xml) · `03029fef473a07a86c97b0319cad26675957da4e62e360191a9f3f759b0d5816` |
| Editor EditMode assembly | 49/49 passed | [`A2-editmode-editor-final.xml`](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-editmode-editor-final.xml) · `d7c4c6baba850807e8eb9f8ec27dae3afe35c7e21f3d822f4734b9773f6e04a0` |
| Avatar Editor assembly | 1/1 passed | [`A2-editmode-avatar-final.xml`](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-editmode-avatar-final.xml) · `c434cd29722115fc70e19c92c8ac2376ccd7669c7cd0ac40e928bc089e6e9208` |
| Single candidate route PlayMode | 1/1 passed | [`A2-candidate-route-isolated.xml`](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-candidate-route-isolated.xml) · `1698788f1c3a4955191ae97b595b07fe5b95ea18107aca51bc960b44b9695d0d` |
| Bilateral candidate route PlayMode | 1/1 passed | [`A2-bilateral-candidate-playmode.xml`](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-bilateral-candidate-playmode.xml) · `1bb360c770b3eb2fce1b06900150dcff319b9b07405d56248f272a8a93399830` |
| Full PlayMode run | 102 passed, 17 failed | [`A2-playmode-full-rerun-20261207.xml`](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-playmode-full-rerun-20261207.xml) · `dcb8d7f77171318849c736daad738f4857ca7790f55593c54cbfad213ea3ac8f` |

The 17 full-PlayMode failures had the same sorted failure-set SHA-256 as the R20 base (`84f7d609d67691430a0d41e226f471d5e0cb6b0782ca9e199774d2197f98e449`); the candidate did not add or remove a failure. The R20 `MissingCollider` path still prevents the full scene test from proving live Elena integration.

The source branch's 19-row synthetic trace [`A2-synthetic-control-trace.ndjson`](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-synthetic-control-trace.ndjson) has SHA-256 `857bb2fb0ae3dbc36d37be4992d65004cb7efbe4cdf42d0d6b5db19e9f6c054a`. It contains 26 joint slots, validity, positions, rotations, and old/candidate 20-control outputs. Positions are synthetic Unity units and control values are normalized 0..1; this is not an optical or human measurement.

Source report and artifacts: [A2 progress report](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-retargeting-20261207/evidence/Neuralife/A2-retargeting-progress-20261207.md).

## A4 integration verification and limits

- Static review confirms the option is serialized on the existing `XRHandsPoseProvider`; it does not create another pose provider, router, host, or Transform writer.
- Static diff check passed after importing the exact source files. Protected public controller/Host/Router/Driver paths remain unchanged.
- No Unity process, test, formal experiment, current-branch XML, Elena scene run, or new trajectory was produced in this integration because the formal scheduler remains `SAFE_STOP`.
- A2's synthetic candidate tests and bilateral software-rig route do not establish optical tracking quality, human motion accuracy, calibrated left/right axes, calibrated flexion ROM, or measured target residuals.
- The candidate remains opt-in until same-input comparison on the current A4 scene verifies all 20 channels, bilateral signs, missing-frame fallback, actual Elena bone response, and non-target motion under an authorized run.
- The A4 source-import record identifies an H02-110 worktree with a different H05-102 `XRHandsPoseProvider` at the same path. That worktree was not modified; reconcile the provider lineage before combining both branches.

For the checked-in R20 control-to-Elena-bone mapping and limits, see [`A2-control-bone-map-20261208`](A2-control-bone-map-20261208/README.md).
