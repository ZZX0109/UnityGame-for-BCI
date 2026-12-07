# R24 piano scene export JSON safety regression

- Date: 2026-12-07 (Unity Editor local session).
- Editor: Unity 2022.3.62f3c1.
- Test Runner mode: EditMode; selected test: `PianoSceneExportKeepsRejectedNonFiniteEventsValidJson`.
- Result: 1 selected test passed, 0 failed. This was a targeted GUI run; Unity did not export an XML result.

The test passes one malformed Host event for an existing piano key through `PianoLabSceneDriver`. The event uses an invalid event and cancel-reason enum, `NaN` event time, `NaN`/positive-infinity contact coordinates, a negative-infinity frame timestamp, and source labels containing a tab, quote, newline, and U+0001 control character. The scene exporter writes non-finite numeric values as JSON `null`, emits `InvalidEnum` for the cancel-reason value, and uses the shared JSON string escaper. `JsonUtility.FromJson` successfully parses the complete exported document and decodes the source label. The piano creates no note onset and retains one refusal.

This is a software serialization regression only; it does not represent measured device or human input.
