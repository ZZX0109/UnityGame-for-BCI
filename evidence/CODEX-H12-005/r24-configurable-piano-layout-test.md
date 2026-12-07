# R24 configurable piano layout targeted verification

- Date: 2026-12-07 (local Unity Editor session).
- Editor: Unity 2022.3.62f3c1.
- Test Runner mode: EditMode; selected filter: `PianoLayoutSupportsConfigurableKeyCountAndMidiRange`.
- Result after the C−1 audio parser fix: 1 passed, 0 failed. This was a single selected test, not the full EditMode suite; Unity did not export an XML result for this GUI run.

The test checked contiguous object IDs and pitch labels for 12 keys from MIDI 60 (`C4`–`B4`), 37 keys from MIDI 57 (`A3`–`A6`), 88 keys from MIDI 21 (`A0`–`C8`), and 12 keys from MIDI 0 (`C-1`–`B0`). It also checked that 89 keys and a 12-key range starting at MIDI 120 are rejected. The audio parser returns the MIDI-0 frequency for `C-1` rather than falling back to A4. The test then constructs twelve configured key objects, initializes `PianoLabSceneDriver`, and asserts the runtime consumer exposes the expected twelve-key map (`C4`–`B4`). After adding this runtime-consumer assertion, I reran the single selected EditMode test in the Unity Test Runner; it showed one passing test and zero failures.

The Unity menu `Neuralife > Experiments > Configure Dexterous Input Piano...` was opened in the same Editor session. Its controls showed the default 24 keys, first MIDI note 60, and range C4–B5. The configuration window was closed without invoking its build button, so this check did not rebuild or overwrite the saved scene.
