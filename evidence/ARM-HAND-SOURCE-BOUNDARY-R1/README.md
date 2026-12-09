# ARM-HAND-SOURCE-BOUNDARY-R1 — Game04

Date: 2026-12-09. This targeted integration check confirms that the Game04 arm joint-frame source lifecycle remains independent of the existing authorized hand-input grant. It changes no skeleton writer and develops no torso control.

## Runtime check

Unity 2022.3.62f3c1, PlayMode; only the new test method was selected:

Neuralife.VirtualHand.PlayTests.UpperLimbRuntimeInputFramePlayModeTests.ArmJointSourceChangeKeepsAuthorizedHandGrantActive

Final result: Passed, 1/1, duration 0.237410 seconds. The XML result and Unity log are the authoritative record.

The test starts from the saved Game04 upper-limb lab scene, submits existing fist controls through the Game04 adapter and hand host, then changes the left arm stream from source arm-source-a at epoch 1 to arm-source-b at epoch 2. It verifies the left motion frame reports the new arm source, the authorized left hand grant remains active with the same source and advances its revision and production-write count, the 20-channel hand output remains valid, the right hand grant remains active and advances independently, and a SourceChanged receipt is emitted.

The first exploratory attempt failed only because it required continuous hand-control arrays to remain bit-for-bit equal across frames. The final assertion checks that the routed output remains a valid 20-channel frame while the authorized route continues writing. Both attempt records are retained.

## Scope and interpretation

Game04 keeps its AuthorizedHandInputGrant as the authority for finger input. Arm joint frames do not grant or replace hand input. The shared runtime continues to own arm-frame validation and per-side source lifecycle; the adapter sends accepted hand controls through the existing host and hand writer. This test is software integration evidence, not live-device, participant, or clinical evidence.

No commit, merge, push, or release was performed. Project HEAD: 1369549cc5722f6937110519369be06ede48e3c8. Current local shared package version: 0.5.0.