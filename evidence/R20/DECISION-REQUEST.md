# R20 决策请求：软件 MANUAL 车道与场景内回放源的输出归属

> 用途：把本文档 **§2 起** 整段投喂给决策模型。§1 是背景，可一并给。
> 仓库：`UnityGame-for-BCI`，分支 `codex/virtual-hand-r20-demo-integration`，HEAD `2f08d3b`。
> 全部事实均可按本文给出的 `file:line` 复核，不需要相信任何口头结论。

---

## 1. 背景（30 秒）

VirtualHand 是一个 BCI/虚拟手工程分支。核心是一套"唯一准入 + 单写者"的生产链：

```
MANUAL / REPLAY / DEVICE / INFERENCE / ASSISTANCE   （五条授权输入车道）
        └─ VirtualHandHost → HandInputRouter（唯一准入 + 每 tick 仅一次写入）
              ├─ JointCommandComposer（每侧）→ HandRigDriver.ApplyRoutedControls（唯一骨骼写者）
              └─ Intent → 协同解码器
```

R20 的目标是做一个统一演示入口 `NeuralifeDemoHub.unity`：场景里**只**放一个
`NeuralifeDemoController`，生产链从已存在的 `PhysicalGraspLab.unity` **additive**
加载，因此全场景永远只有 1 个 Host / Router / Composer / Executor。
四种模式共用同一条链，切换模式只换驱动方式，不换实现。

四个模式：`JointControl`（软件 MANUAL）、`PhysicalGraspReplay`、`InHandManipulationReplay`、`KeyboardPrototype`。

当前回归：EditMode 659/659、R19 场景 2/2、R19 物理 7/7、授权车道 4/4、Stage2 11/12
（1 项历史既有失败，已在干净基线复现）、**Demo Hub 5/6**。

---

## 2. 待决策的问题（一句话）

> **当一条已获授权的软件 MANUAL 车道，与场景里一个仍在持续产出 accepted frame 的
> 跟踪/回放源同时存在时，最终骨骼输出应该归谁？这个归属应该写成 Router 的仲裁规则，
> 还是靠场景装配（谁注册源）来保证？**

这个问题卡住了 Demo Hub 的唯一一条未绿用例。

---

## 3. 已确认事实（可复核）

### 3.1 失败现象

用例 `JointControlAuthorizedInputMovesRealElenaBone`
（`Assets/VirtualHand/Tests/PlayMode/R20DemoIntegrationPlayModeTests.cs:78-105`）
在最后一断言失败（`:101`）：提交 8 帧满弯曲 MANUAL 控制后，真实 Elena 左手
`index_02` 骨骼的 `localRotation` 变化量为 0。

同一次运行中同时观测到（记录于 `evidence/R20/IntegrationReport.md:159-168`）：

| 观测项 | 值 | 含义 |
|---|---|---|
| 快照 `Source` | `Manual` | 车道认的是软件 MANUAL |
| 快照 `Active` | `true` | 有车道在线 |
| 快照 `LastRefusal` | `None` | 路由没有拒绝任何东西 |
| `ProductionWrites` | `12` | `FinalOutput` 车道历史上发布过 12 次（**不等于** MANUAL 写了 12 次骨骼） |
| 快照 `ComposedControls20` | `null` | **当前 tick 没有最终输出** |
| `Driver.LastControls[4]` | `0` | 骨骼拿到的是张开姿态，不是提交值 |

**这四条不是数据自相矛盾，而是一个合法状态**：按 `:578` 的构造，
`Active` 只表示"有候选车道在线"，`ComposedControls20` 只在 `FinalOutput.Active`
时才非空。所以"车道在线但当前不拥有最终输出"完全是组合出来的正常结果。
真正需要解释的是**为什么最终输出不归软件车道** —— 这才是问题的入口。

### 3.2 两个字段为什么不同源

快照的这两个字段来自**不同**判据
（`Assets/VirtualHand/Scripts/Runtime/Input/HandInputRouter.cs:577-590`）：

```csharp
snapshot = new AuthorizedHandInputSnapshot(
    final.Active || primary != null,      // Active  ← 只要"有车道在线"就为 true
    ...
    final.Active ? final.Controls : null, // ComposedControls20 ← 只在最终输出有效时非空
```

而 `final` 是 `FinalOutput` 这条合成车道，由 `PublishFinalLane`（`:1167-1185`）
写入、由 `InvalidateFinal`（`:1196`）清空。

快照能**直接**证明的只有一件事：**本 tick 有候选车道在线，但 `FinalOutput` 无效**，
因此软件车道不拥有最终骨骼输出。

`ProductionWrites` 取的是 `final.Revision`（`:1156-1157`），能到 12 说明
`PublishFinalLane` 历史上执行过 12 次；但**不能**据此推出这些发布都属于 MANUAL，
也不能推出 MANUAL 的值最终到达过骨骼。精确的交替顺序与每次发布的来源归属，
需要逐 tick 事件记录（本轮诊断探针已回滚，未入库），当前**不作此断言**。

### 3.3 谁在抢

`ApplySide` 的跟踪分支（`HandInputRouter.cs:823-874`）在本轮已修成"仅在新帧时抢占"
（`:833-852`）：

```csharp
if (route.Ingress.HasAuthorizedSoftware &&
    (route.Epoch != epoch || route.Revision != revision))   // 只有真正新帧才抢占
{
    ...
    LoseAllAuthorizedLanes(route,
        AuthorizedHandInputRefusal.TrackedSourcePreempted, preserveTrackedOutput);
}
```

这条修复解决了"源静默后仍拿旧帧反复抢占"的死循环，但**没有**解决
"源持续产出新帧"的情况 —— 此时软件车道每个 tick 都会被合法地抢占掉。

而这个源在 Hub 里是**必然存在**的：

- Hub 会 additive 加载 `PhysicalGraspLab.unity`
  （`Assets/VirtualHand/Experiments/PhysicalGrasp/NeuralifeDemoController.cs:37, 79-91`）；
- 该场景的 `ContactGraspLabDriver.Initialize()` 无条件注册回放源
  （`Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspLabDriver.cs:503`）：
  ```csharp
  host.SetTrackedSource(_source, trustedDevice: false);
  ```
- `PhysicalGraspLabDriver.Initialize()`（`:294-321`）会调用 `PrimeSeparatedReplay()`，
  再把 `_sourceTimestampS` 归零后重新预热；
- 即使 `externalExperimentControl = true` 让 `FixedUpdate` 提前返回（`:264-265`），
  **源本身仍然注册在 Host 上，仍然可以返回 accepted frame**。

而 Router 的既有语义是明确的"跟踪优先"（`HandInputRouter.cs:234` 类注释：
`The only control writer on routed rigs. Tracked input precedes controller fallback.`）。

也就是说：**按现有语义，这个用例的期望本身就是不被支持的**。这不是 bug 修不修的问题，
是一个没写进设计的策略空缺。

### 3.4 已经排除的可能（不要再往这些方向诊断）

- 选错 rig：用例按 `d.IsMirrored` 取原生 Elena 左手（`test:85-88`）。
- 车道未准入：`ManualGrant != null` 已断言通过（`test:83`）。
- 时间戳 / 修订号冲突：`LastRefusal == None`，且 8 次 `SubmitManual` 全部返回 `true`。
- 旧帧反复抢占：已修为"仅新帧抢占"（`:833-852`），问题依旧。
- 单写者被破坏：全场景 Host/Router/Executor/Controller 各 1 个，`v3-authorized` 4/4 已证。
- 车道本身不能驱动骨骼：同一套 MANUAL 车道在 `AuthorizedManualIngressPlayModeTests`
  里 4/4 驱动了真实骨骼。**这是 Hub 场景的组合问题，不是车道问题。**

---

## 4. 候选方案

### 方案 A：模式级输入互斥（在场景装配层解决）

进 `JointControl` 时把这套 Lab **自己持有的、双手共用的**回放源整体停用并摘除
（当前 `SetTrackedSource` 是全局来源，没有 per-side 能力，不能按单只手下手），
进回放模式时再挂回并重新预热。

- ✅ 不动 Router 仲裁语义，单写者与"跟踪优先"都保持不变
- ✅ 改动面最小，语义最好解释："演示同一时刻只有一个输入源在跑"
- ✅ 与当前产品语义一致：R20 的四个模式本来就是双手整体切换
- ⚠️ 必须保证 DEVICE 可信路径（`trustedDevice: true`）不受影响 ——
  若 Host 当前挂的不是本 Lab 的源，应当**拒绝进入**而不是全局清空
- ⚠️ 摘/挂的时序必须显式同步，不能靠 `Update`/`FixedUpdate` 之间的偶然顺序

### 方案 B：Router 增加"显式授权软件车道优先于跟踪"

当软件车道持有未撤销的 grant 且最近 N 个 tick 有更新时，tracked 不得抢占。

- ✅ 表现层最符合"我按了按钮就该听我的"的直觉
- ❌ 直接改核心仲裁语义，等于推翻 `:234` 的"跟踪优先"声明
- ❌ 与 DEVICE 语义冲突：真机佩戴时软件车道可能把真人手顶掉
- ❌ 需要重跑 R19 全部物理/场景/授权测试，回归面最大
- 风险最高，收益主要是演示观感

### 方案 C：让 Lab 场景不在默认初始化时注册回放源

只在真正进入回放模式时才 `SetTrackedSource`。

- ✅ 语义干净：源的生命周期跟模式走
- ❌ 动的是 R19 已定稿的实验场景初始化顺序，牵连 7/7 物理与 11/12 Stage2
- ❌ `PrimeSeparatedReplay` 预热与 `_sourceTimestampS` 归零的逻辑要一起搬

### 方案 D：Hub 的 JointControl 不加载 Lab 场景

- ❌ 与 R20 的核心约束"唯一生产链、不出现第二套 Host/Router"直接冲突，不建议

---

## 5. 需要你决定的三件事

请按下面格式回答，不要泛泛而谈"建议加强测试"：

1. **选哪个方案**（A/B/C/D/其它），一句话理由。
2. **"最终输出归属"应该表达成什么**：一条 Router 仲裁规则，还是一条场景装配不变量？
   如果是规则，请写出判定条件（谁能抢占谁、什么条件下）；如果是不变量，请写出
   必须成立的一句话约束。
3. **对既有证据的影响**：这个决定是否会让
   `v2-authorized 4/4`、`v2-r19-physics 7/7`、`v2-stage2 11/12` 需要重跑？
   给出必须重跑的最小集合。

---

## 6. 硬约束（不建议越过）

- 不得通过修改测试断言让它变绿；断言表达的是产品意图，不是实现细节。
- 不得引入第二套 Host / Router / Composer / Executor。
- 不得用 wall-clock sleep / 固定帧数等待来"稳定"批处理下的时序。
- 不得把软件 MANUAL/REPLAY 输入显示成 DEVICE。
- `FingerTransfer_RebasesOnceAndKeepsOneBinding` 是本轮之前就存在的失败
  （已在干净基线 `d4b1692` 独立复现，independent trace verifier 报同一违约），
  **不在本次决策范围内**，不要把它和这个问题混为一谈。

---

## 7. 相关锚点速查

| 主题 | 位置 |
|---|---|
| 失败用例 | `Assets/VirtualHand/Tests/PlayMode/R20DemoIntegrationPlayModeTests.cs:78-105` |
| 快照构造（Active / ComposedControls20 分叉） | `Assets/VirtualHand/Scripts/Runtime/Input/HandInputRouter.cs:577-590` |
| 跟踪抢占判定 | 同上 `:823-874`、`:833-852` |
| 最终输出发布 | 同上 `:1167-1185` |
| 最终输出失效 | 同上 `:1196` |
| 生产写入计数 | 同上 `:1156-1157` |
| 回放源注册 | `Assets/VirtualHand/Experiments/ContactGrasp/ContactGraspLabDriver.cs:503` |
| Lab 初始化 / 预热 | `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLabDriver.cs:294-321` |
| JointControl 模式入口 | `Assets/VirtualHand/Experiments/PhysicalGrasp/NeuralifeDemoController.cs:132-138` |
| Hub 加载 Lab 场景 | 同上 `:37`、`:79-91` |
| 已记录的未绿项说明 | `evidence/R20/IntegrationReport.md:151-178` |
| 全量测试数字（自动生成） | `evidence/R20/TestSummary.md` |

---

## 8. 裁决结果（已采纳，本节为实现依据）

裁决方结论：**方案 A**，通过 Lab 驱动管理回放源生命周期实现，不扩展 per-side。

### 8.1 归属表达形式：规则 + 不变量

Router 侧仲裁规则（最终输出所有权归 Router）：

```text
每一侧、每一个生产路由 tick：
  若 trackedSource 存在 && CanRouteTracked(side) && TryGetAcceptedFrame(side) 成功
     → 本 tick 最终骨骼输出归 tracked source
     → 若 (epoch, revision) 是新身份：抢占并失效软件车道
     → 若只是同一 accepted frame 重复：软件车道状态可保留，
       但软件车道仍不得发布本 tick FINAL_OUTPUT
  否则
     → 进入软件回退仲裁，按现有优先级选最高合格软件车道
       （MANUAL 高于软件 REPLAY 与更低优先级的 Inference/Assistance）
```

场景装配侧不变量（是否让两个源并存归场景）：

```text
签发或提交 MANUAL grant 之前，Host 中不得存在由当前 Lab 拥有、
且仍可为任一手返回 accepted frame 的 tracked 回放源。
进入任何 Replay 模式前，必须先结束 MANUAL，再挂载并预热唯一回放源。
```

### 8.2 实现要求

- 在 `ContactGraspLabDriver` 上提供 `DeactivateOwnedReplaySource()` /
  `ActivateOwnedReplaySource()`，**只移除该 Lab 自己持有的源**。
- 若 Host 当前 tracked source 不是本 Lab 的源（尤其是可信 DEVICE），
  `JointControl` 必须**拒绝进入**，不得调用全局清空。
- 不能只设 `PhysicalGraspLabDriver.enabled = false` 或
  `externalExperimentControl = true`：源由 `ContactGraspLabDriver` 注册，
  这两件事都不会把它从 Host 摘掉。
- 切换顺序显式同步，不使用 sleep / 固定帧等待 / 轮询等待：
  ```
  进 JointControl：停回放驱动 → 摘除本 Lab 自有源 → 确认 Host 不再接受该源
                   → 签发 MANUAL grant → 接受 MANUAL 帧
  进 Replay      ：撤销 MANUAL grant → 清理旧软件最终输出 → 挂载回放源
                   → 重建 epoch / 预热 → 启动回放
  ```

### 8.3 裁决给出的最小重跑集合

| 测试 | 必须重跑的理由 |
|---|---|
| `R20DemoIntegrationPlayModeTests`（6） | 直接验证 MANUAL 输出、模式切换、回放重新挂源；原失败断言须原样通过 |
| `AuthorizedManualIngressPlayModeTests`（4） | 确认 Router 语义没被改成"软件优先" |
| `PhysicalGraspLabScenePlayModeTests`（2） | A 改了源的挂/摘/重初始化时序 |
| `InHandManipulationLabScenePlayModeTests`（12） | Stage 2 复用同一回放源与 Host |

**无需重跑**：`PhysicalGraspPhysicsPlayModeTests`（7/7，A 不动 Executor / Joint / 物理约束）、
全量 659 项 EditMode（除非实现过程改了公共 API / asmdef / 序列化字段）。

### 8.4 裁决对本文件前几版措辞的更正（已在上文修正）

1. `Active=true` + `ComposedControls20=null` **不是自相矛盾**，是合法状态。
2. `ProductionWrites=12` **不能**表述为"MANUAL 写了 12 次骨骼"，只能说明
   `FinalOutput` 历史上发布过；归属仍需 `FinalOutput` + source + driver 读回共同证明。
3. 方案 A 措辞**不能**暗示已有 per-side 能力。
4. 不能宣称"四模式已验证"——只能说可进入且唯一生产链成立，
   JointControl 的实际骨骼输出当时仍失败（Demo Hub 5/6）。
5. "发布→失效→再发布的拉锯"表述过强，已改为"当前 tick 无最终输出"。

### 8.5 落地结果

按 A 实施后，裁决给出的最小集合全部重跑（原始 XML 在
`evidence/R20/test-results/v3-*.xml`，数字由 `Tools/Summarize-TestEvidence.ps1` 生成）：

| 运行 tag | 结果 | 说明 |
|---|---|---|
| `v3-demo-hub` | **6 / 6** | 含此前失败的 `JointControlAuthorizedInputMovesRealElenaBone` |
| `v3-authorized` | 4 / 4 | 未被改成"软件优先"，既有抢占/撤销/恢复语义保持 |
| `v3-r19-scene` | 2 / 2 | 摘/挂/重初始化时序未破坏回放 |
| `v3-stage2` | 11 / 12 | 失败项仍是既有的 `FingerTransfer_RebasesOnceAndKeepsOneBinding`，未新增失败 |

实施要点（与 §8.2 逐条对应）：

- `ContactGraspLabDriver.DeactivateOwnedReplaySource()` / `ActivateOwnedReplaySource()`
- `VirtualHandHost.TryDetachTrackedSource(source)`：只在 `ReferenceEquals` 且非 measured
  时摘除，否则返回 false；调用方据此**拒绝**而非全局清空
- `NeuralifeDemoController.EnterMode`：先认领归属，再进模式
- 未新增任何 Host / Router / Composer / Executor，未改测试断言，未使用 sleep


