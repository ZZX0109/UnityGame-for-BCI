
## r14 (hb-20261202-2020) - lossless ticket identity + eviction re-qualification + production Submit route

Review: "FIFO bounded; targeted tests explicitly require that tickets evicted allow old seq to re-qualify. Key compressed to 16-bit epoch/seq, and no runtime production call for external Submit."

**Fixes**

1. LOSSLESS ticket identity (VirtualHandHost.TakeFrameAuthority): the r13 16-bit epoch/seq compression + XOR mixing into the timestamp bits is REPLACED by the exact tuple `(side, timestamp-bits, epoch, sequence)`. Distinct producers can no longer fold onto one key. Test `R14_TicketIdentityIsLossless_DistinctProducersDoNotCollide`: same stamp with seq 1 vs 65537, epoch 1 vs 65537, and the other side are all DISTINCT tickets; the exact same tuple stays once-consumed.
2. Eviction re-qualification is now EXPLICITLY covered: `R14_EvictedTicket_MayReQualify_WhileLiveOnesStayConsumed` admits ticket 1, pushes it out of the 4096-slot FIFO window, asserts it RE-QUALIFIES, and asserts a still-live (non-evicted) ticket cannot be consumed twice.
3. PRODUCTION Submit call site: `KeyboardLabSceneDriver` gains the auto-drill production route - with a bound `TrackedJointFrameSource`, `Update` (and EditMode-invokable `DrillTick`) submits REAL positioned probe frames through `Submit` (one producer clock, strict monotonicity, typed valid tip at the declared key center); the accepted authority route (KeyboardHostAuthorityLink grant incl. the Host ticket gate, then KeyboardContactBridge.ConsumeJointFrame) types the letters. The ingress is NOT touched directly in this mode. Test `R14_ProductionDrill_TypesThroughSubmitAndAuthorityRoute` drives press/lift frame pairs for F/D/S/A through the full chain and asserts the typed text "FDSA" plus bridge.IsHostAuthorized.

**Results** (Unity 2022.3.62f3c1, EditMode, XML tracked in evidence/)

- Targeted `Neuralife.VirtualHand.Tests.KeyboardLabSceneWiringTests`: **21/21 pass** (r14-results.json).
- Regression `Neuralife.VirtualHand.Tests`: **210/211 pass**; the single failure is the pre-existing -nographics avatar pixel baseline (AvatarBlueOutlineRenderTests, environment-only, unrelated to H12-101).


## r15 (hb-20261202-2219) - Host holds the current per-hand authorized source

Review: "唯一非测试 Submit 来自 auto-drill 合成点，Host 缺该票据所绑定的当前每手已授权来源。"

**Fixes**

1. `VirtualHandHost.RegisterAuthoritySource(side, source)` / `AuthorizedSource(side)`: the Host HOLDS the current per-hand authorized source. `KeyboardHostAuthorityLink.BindSource` registers the bound source, so the auto-drill Submit point produces tickets bound to the LIVE registered producer.
2. `TakeFrameAuthority` now requires the presenting source to ReferenceEquals the registered one (optional `presentingSource` parameter; the link passes `_source`). A stale, detached, or impostor producer can never grant — including an impostor replaying the exact (side, timestamp, epoch, sequence) identity.
3. Tests: `R15_TicketFromUnregisteredOrSwappedSource_IsRefused` (registered grants; stranger refused; source switch disowns the old source; disown via null closes the hand) and `R15_AutoDrillSubmit_BindsTheRegisteredSource` (bound ticket granted; impostor replaying the identity refused).

**Results** (Unity 2022.3.62f3c1, EditMode, XML tracked in evidence/)

- Targeted `Neuralife.VirtualHand.Tests.KeyboardLabSceneWiringTests`: **23/23 pass** (r15-results.json).
- Regression `Neuralife.VirtualHand.Tests`: **212/213 pass**; the single failure is the pre-existing -nographics avatar pixel baseline (unrelated).

