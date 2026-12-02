
## r5 (hb-20261202-2020) - scene Host wiring + host-Update chain + variable probe truth

Review: "Host 只枚举同 GameObject 的回调。钢琴场景仍无该 Host 与实装授权探针接线。新增测试直接调用 HostTick，绕过 Host Update，碰撞探针被恒定标实。"

**Fixes**

1. SCENE HOST WIRING: `VirtualPianoLabBuilder.BuildScene` now adds a REAL `VirtualHandHost` to the piano root, with the bridge on the SAME GameObject (the host enumerates `GetComponents<IHostFrameTick>()`, same-GO only) — the built scene runs the reviewed production chain. Test `R5_SceneCarriesWiredHost_AndBridgeOnSameRoot` asserts host+bridge presence and the bridge is in the enumerated tick chain.
2. HOST UPDATE CHAIN (no more HostTick bypass): the host gains `ExecuteUpdateTick(double? clockOverride = null)` — the SAME body Update runs (router, adapter, IHostFrameTick chain). The r5 test drives `host.ExecuteUpdateTick(clock)` with an ADVANCING clock; no test invokes bridge.HostTick directly.
3. VARIABLE PROBE TRUTH: builder resting probes HOVER 5 cm above the key plane (scene starts SILENT); the test presses by moving the probe to the key centre (engine truth: inside the collider, sd=-0.006 <= EnterThreshold -0.005, FSM debounces 2 in-zone samples -> Down) and lifts afterwards — hover/press/hover transitions, never a constant touched probe. `R5_HostUpdateChain_VariableProbeTruth_TypesOnPressOnly` asserts 0 onsets on hover, onset C4 on press through the host chain, and no further onset on lift.

**Results** (Unity 2022.3.62f3c1, EditMode, XML tracked in evidence/)

- Targeted `Neuralife.VirtualHand.Tests.GLMH12105Tests`: **15/15 pass** (r5-results.json).
- Regression `Neuralife.VirtualHand.Tests`: **635/636 pass**; the single failure is the pre-existing -nographics avatar pixel baseline (unrelated).

