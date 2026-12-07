# R24 assistance participation export targeted verification

- Date: 2026-12-07 (Unity Editor local session).
- Editor: Unity 2022.3.62f3c1.
- Test Runner mode: PlayMode; selected test: `IntegratedExportReportsAssistanceSeenInPianoRawEvents`.
- Result: 1 selected test passed, 0 failed. The Unity Test Runner showed a green check for the selected test; this was a targeted GUI run, not the full PlayMode suite, and Unity did not export an XML result.

The test creates a piano raw input event marked `AssistanceActive`, exports through `IntegratedDexterousInputLabDriver`, and verifies the top-level `automatic_assistance_participated` field is `true` while the raw event retains `assistance_active:true`. The existing bimanual keyboard export test also asserts that the top-level field is `false` when neither input route used assistance.

This verifies software event aggregation only. It does not identify physical assistance or measured human/device behavior.
