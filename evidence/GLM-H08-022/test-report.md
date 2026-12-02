
## r6 (hb-20261202-2020) - real-scene initialization + engine-truth observation write + production call site

Review: "FrameContactHostConsumer 只由测试 AddComponent/Initialize，真实场景没有初始化、碰撞观察写入或调用点。"

**Fixes**

1. REAL-SCENE INITIALIZATION: the consumer is now SELF-SUFFICIENT on the host rig. `Awake` arms it through the new public `EnsureArmed()` - its own two per-hand FSMs, its own pose buffer (when none is wired) and its own evidence logger. Injected shared instances still take precedence (the test path). No test has to call Initialize first for the scene path to work.
2. COLLISION-OBSERVATION WRITE PATH: `WriteCollisionObservations(side)` fills the observation array from ENGINE TRUTH - Physics.SyncTransforms + Physics.OverlapSphere(probe.position, 6 mm) per fingertip probe (the accepted H12-105 pattern), writing the canonical 0-based distal slots 5/10/15/20/25 the adapter reads. Probes are laid out hand*5+finger (left 0-4, right 5-9).
3. THE PRODUCTION CALL SITE: `Update` (body in public `TickFromHost`) writes both sides' observations then flushes both sides from the pose buffer every frame; the adapter admission gate keeps redundant flushes idempotent. EditMode tests invoke `EnsureArmed()`/`TickFromHost()` directly (no lifecycle playback, no SendMessage).

**Results** (Unity 2022.3.62f3c1, EditMode, XML tracked in evidence/)

- Targeted `Neuralife.VirtualHand.Tests.GLMH08022Tests`: **31/31 pass** (r6-results.json).
- Regression `Neuralife.VirtualHand.Tests`: **422/424 pass**; both failures are PRE-EXISTING and unrelated (avatar pixel baseline is -nographics environmental; FreshPush_PreservesProvenanceLattice verified failing on the unmodified r5 baseline via git stash).

