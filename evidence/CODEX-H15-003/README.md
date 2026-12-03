# CODEX-H15-003 evidence staging

Scope: guarded production MANUAL/REPLAY ingress for bilateral 20-channel
controls and rigid wrist poses through the existing Host/Router/HandRigDriver
single-writer chain.

Files in this directory before independent execution:

- `CodexIntegrationGuide.md` — API, lifecycle, priority and safety boundary.
- `expected-ingress-decisions.json` — reviewable expected decisions for the
  deterministic targeted fixture.

`expected-ingress-decisions.json` is a specification fixture, **not a test run
receipt**. No Unity result XML, pass count, timestamp, or machine claim is
fabricated here. The focused Unity runner must produce any execution receipt
after implementation and static review are complete.

Static review completed on 2026-12-02 with the Unity 2022.3.62f3c1 Roslyn
response-file configuration: the complete runtime assembly, the complete
EditMode assembly plus `AuthorizedManualIngressTests.cs`, and the complete
PlayMode assembly plus `AuthorizedManualIngressPlayModeTests.cs` compiled with
exit code 0. This is compile evidence only; Unity Editor import and test
execution were intentionally not run or claimed.

The implementation deliberately leaves contact, ownership, grasp coordination,
and physical execution files untouched. Software frames remain software-only
and cannot become qualified DEVICE measurements.
