# R24 manual spatial keyboard run: two fingers, two targets

- Captured: 2026-12-08 local time in the isolated R24 Unity 2022.3.62f3c1 PlayMode.
- Operation: the operator used the left hand controls in the running lab to press and release spatial key D with Left.Middle, then moved the pose and used Left.Index to press and release spatial key C.
- Trial: Keyboard / FirstPerson, reference da, final text dc, CER 0.5. The trial ended with 2 accepted downs, 0 typed refusals, and 0 live episodes. The input mismatch is retained as observed.
- Event trace (Unity realtime seconds):

  | Kind | Finger | Target/output | Episode | Time | Duration | Epoch | Revision |
  |---|---|---|---:|---:|---:|---:|---:|
  | Down | Left.Middle | D / d | 373381 | 1161.79 | — | 2 | 245208 |
  | Up | Left.Middle | D | 373381 | 1190.46 | 28.66 s | 2 | 251112 |
  | Down | Left.Index | C / c | 373402 | 1394.52 | — | 2 | 294695 |
  | Up | Left.Index | C | 373402 | 1418.96 | 24.44 s | 2 | 299704 |

- Export summary: 10,040 raw events, 5,019 contact candidates, 2 accepted downs, 0 refusals, and no active episodes. The JSON preserves the contact candidate/down/held/up sequence and source, truth source, timestamps, epoch, revision, episode, actor, target, and applied text.
- Provenance: software_replay_slider_control, contact authority software_replay, measured_device_input=false, automatic_assistance_participated=false. This is direct spatial manipulation of the software pose controls through the shared contact chain, not measured human movement, real-device input, or rehabilitation evidence.
- The exported trial duration is 1,308.9 s because it includes extended manual alignment and observation. Its WPM value is not a typing-performance result.
- Files: r24-manual-two-finger-two-target.json (unmodified app export), r24-manual-two-finger-two-target.png (PlayMode capture).
