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
| `ProductionWrites` | `12` | 确实发生过多轮生产写入 |
| 快照 `ComposedControls20` | `null` | **当前 tick 没有合成输出** |
| `Driver.LastControls[4]` | `0` | 骨骼拿到的是张开姿态，不是提交值 |

这四条摆在一起是自相矛盾的，矛盾点正是问题的入口。

### 3.2 矛盾的代码解释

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

所以 `Active=true + ComposedControls20=null` 的唯一解释是：
**某个 tick 里车道被准入、`final` 被 `InvalidateFinal` 清掉了，但车道本身还在。**

`ProductionWrites` 取的是 `final.Revision`（`:1156-1157`），能到 12 说明
`PublishFinalLane` 确实执行过 12 次，之后被清空 —— 即"发布 → 失效 → 再发布"的拉锯。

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
- 单写者被破坏：全场景 Host/Router/Executor/Controller 各 1 个，`v2-authorized` 4/4 已证。
- 车道本身不能驱动骨骼：同一套 MANUAL 车道在 `AuthorizedManualIngressPlayModeTests`
  里 4/4 驱动了真实骨骼。**这是 Hub 场景的组合问题，不是车道问题。**

---

## 4. 候选方案

### 方案 A：模式级输入互斥（在场景装配层解决）

进 `JointControl` 时把该侧的 tracked source 摘掉（`SetTrackedSource(null)`
或按 side 停用），进回放模式时再挂回。

- ✅ 不动 Router 仲裁语义，单写者与"跟踪优先"都保持不变
- ✅ 改动面最小，语义最好解释："演示同一时刻只有一个输入源在跑"
- ⚠️ `SetTrackedSource` 是全局的（非 per-side），摘掉会同时影响另一只手；
  需要确认 `SetTrackedSource` 是否该扩展为 per-side，还是改用 `_physicalLab` 的启停
- ⚠️ 必须保证 DEVICE 可信路径（`trustedDevice: true`）不受影响
- ⚠️ 摘/挂的时序若在 `Update` 与 `FixedUpdate` 之间错位，会引入新的抖动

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
