# Unity capability publication · 2026-12-01

- Arm reach geometry from `5b93379566ad860f83f57d815e1023ddea4bf3ae`. Independent EditMode 11/11.
- Virtual keyboard geometry and diagnostic scene from `45afe8860903eca80546eae08fc5dd6597301ca3`. Independent EditMode 13/13.
- On the combined release tree based on `e9a30c710f32e0d7acf1cc163eee62a8a7867d28`, both suites passed 24/24. Unity `2022.3.62f3c1` exited 0. NUnit run started at `2026-12-01 11:00:32Z`.

To reproduce, run Unity with `-batchmode -nographics -runTests -testPlatform EditMode`, using the project root and test filter `Neuralife.VirtualHand.Tests.ArmReachGeometryTests;Neuralife.VirtualHand.Editor.Tests.VirtualKeyboardGeometryTests`.
