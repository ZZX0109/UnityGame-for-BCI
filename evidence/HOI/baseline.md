# HOI 2026-12-15 — pre-change counterexamples

Fetched origin with prune. Desktop origin 1598fed343b3f596421493cb58843ac41be3a369 contains 9ad40206. Independent desktop branch starts from local 7688ae4c174e02226b0164ddc3138bb672f4a407 (+3 eye records / signal fixes, clean). Tracking 8d9e8ae19d191a5244e55bd9849a3b3681fbc363, bench df4c7c61798b7638a19c252b5f27d354a1520f49, driving 49ddc4c46f3381770cdd8299645a171377fb7d51 are separate projects. Unity 2022.3.62f3c1, StandaloneWindows64 editor, desktop XR Hands 1.4.0 / OpenXR 1.11.0. Headset installation unknown.

Static or arithmetic witnesses below are not runtime passes.

* T01–03 BilateralTaskMenu.TickHand only reads the rising edge and empty targets created by BilateralSceneWiring. TryGrab expands bounds by 30 mm, accepts (51,51) mm although sqrt(2)*51−37.5 = 34.6249 mm from the cylinder. The manual sampler instead rejects unsupported digits, losing touch in its accepted channel.
* T04–06 DeskPoint uses center.y−size.y/2. 50 mm slab => −50 mm. Free 406 overlaps the ADL cup footprint. Follow overwrites position and discards rotation. Existing manual executor already captures inverse(palm)*body and checks generation.
* T07–12 Pour projects backwards too. Lid seats 62 mm above jar center, passes 40 mm without lift. 40 mm gap accumulates 40 mm in 2 s. Tray target is 80 mm away within 90 mm, remote second grip accepted, stale midpoint early return. Static overlap scores a slice.
* T13–16 StartAction sets Holding with no binding, ApplyKeys bypasses OperatorActed. Scaled marker error 60*0.128=7.68 mm; face dots buried. Preserve FinePinch replay separately.
* T17–18 Legacy depth for 3 mm offset and 6 mm depression: black −3.5 mm, white −6 mm. A box edge is not a switch; keyboard already has a separate travel model.
* T19–20 26 valid joints do not imply surface contact. Old task_hold and constraint_acquired both call RecordHold, with uncalibrated clocks.
* T21–23 max(5,5)−6=−1 mm vs hypot(5,5)−6=+1.071068 mm. Channel dropout is not zero pressure. Mouse-follow animation is assisted.
* T24 No common independent surface reference in the baseline. Device replay and headset data require separate evidence.
