# R20 — 统一演示版本代码整合报告

## 1. 基线与工作区

| 项 | 值 |
|---|---|
| 仓库 | `ZZX0109/UnityGame-for-BCI` |
| 新分支 | `codex/virtual-hand-r20-demo-integration` |
| 工作区 | `C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261201/r20-demo-integration` |
| 基线 SHA（代码来源 1 / 主动掌内操作） | `d4b1692f6227ad1652f54a9b680d492a0d0d2cc8` |
| 授权手动输入来源 | `32812d3ad552767ff13f8b916481b81e3508098b` (`codex/virtual-hand-authorized-manual-ingress`) |
| 键盘候选来源（仅选择性移植） | `327fe92f5003da5306728db7865bc01c87e9e633` (`agent/glm-h12-101`) |
| 建立时状态 | 以 `d4b1692` 为 worktree 起点（该 commit 即创建时 HEAD）。创建瞬间的 `git status` 未留快照，不做"当时为 0 改动"的声明；当前分支含 2 笔提交，工作区干净（`git status -sb` 可复核） |
| Unity | `2022.3.62f3c1`（`D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe`） |
| 未触碰分支 | `codex/virtual-hand-stage2-inhand-r19`、`codex/virtual-hand-authorized-manual-ingress`、`codex/virtual-hand-cycle01-r18-integration`、`main` |

### 待合并公共文件（逐段核对）

`HandInputRouter.cs`、`JointCommandComposer.cs`、`VirtualHandHost.cs`、
`HandSynergyInputProvider.cs`、`ContactGraspAssemblyInfo.cs`、公共 asmdef、
公共双手 prefab；键盘可视化/布局/输入组件（`Scripts/H12/*`）按需移植。
Stage 2 物理链（Host / Router / Driver / contacts / coordinator / mapper /
executor / labs）保留于基线，未从旧分支重复合并。

## 2. 合并与冲突处理

1. **授权手动输入**：`32812d3` 相对 merge-base `885f5a7` 只有一个独有提交，
   以 `git cherry-pick --no-commit` 合入，**无文本冲突**。逐段复核：
   - `HandInputRouter.cs`：新增 `AuthorizedHandInputSource/Grant/Frame/Decision`
     与 fail-closed 准入、epoch/revision/timestamp 单调性、grant/loss/recovery/revoke
     生命周期；原有 DEVICE、INFERENCE、ASSISTANCE 分道保留；每 tick 仍只有
     `Driver.ApplyRoutedControls` 一处 Rig 写入。
   - `JointCommandComposer.cs`：新增 `manual/replay/device` provenance 与
     `Reset(currentControls)`；原有 Measurement/Prediction 路径保留。
   - `VirtualHandHost.cs`：新增 `TryAuthorizeSoftwareInput` /
     `TrySubmitAuthorizedInput` / `EndAuthorizedInput` / `RevokeAuthorizedInput`
     / `TryGetAuthorizedInputSnapshot`；DEVICE 仍仅由
     `SetTrackedSource(..., trustedDevice: true)` 取得。
   - `HandSynergyInputProvider.cs` / `ContactGraspAssemblyInfo.cs`：新增 Intent
     来源桥和 internals 可见性，未改物理语义。
2. **合并后修正（真实行为缺陷，非文本冲突）**：每条给 `file:line` 锚点，可按锚点复核。
   - `HandInputRouter.RouteInput`（`HandInputRouter.cs:694-708`，字段 `:372`）：同一帧内的
     显式 lab 路由被 `Time.frameCount` 去重吞掉，改为单调递增的 `_lastRouteTick`；
     否则 lab 与生产 tick 落在同一帧时第二次路由无效。
   - `VirtualHandHost.ApplyEnabled`（`VirtualHandHost.cs:280-310`）：当 `controllerPair` 存在时
     提前返回，导致两只手 rig 永远不会被 Host 激活（多个生产场景的 hand root 出厂为
     disabled），生产写入因此永远无法落地；改为无论是否存在 pair 都执行 rig 激活/停用。
   - `HandInputRouter.TryGetTrackedWrist`（`HandInputRouter.cs:742-748`）：首次写入前要求
     非零 `route.Epoch`，而 `Epoch` 只有写入后才置位，形成"手不显示→不能写→不置位→
     手不显示"的死锁；增加基于首个已接受帧（`TryGetAcceptedFrame`）的 bootstrap 手腕。
   - `HandInputRouter.ApplySide`（`HandInputRouter.cs:851-870`）：展示层在无跟踪时会把生产
     hand root `SetActive(false)`，而该侧可能已有准入的软件车道；原实现遇到失活 driver
     直接放弃本 tick，导致软件 MANUAL/REPLAY 车道无法落地。改为：**已授权车道在写入 tick
     内把自己这一侧的 rig 拉起**，然后照常走同一写入路径。不新增写入者、不新增接触判定。
     仅在真实源丢失/被抢占时才 `LoseAllAuthorizedLanes`（`:815-817` 跟踪抢占、`:845-847`
     driver 不存在）。
   - `VirtualHandHost.ApplyEnabled(false)`（`VirtualHandHost.cs:287`）补齐
     `RevokeAllAuthorizedInput()`，保证禁用后必须新 grant + 新 epoch。
   - `HandInputRouter.ApplySide` 跟踪抢占（`HandInputRouter.cs:833-847`）：原实现在
     提供方仍在返回"上一次已接受帧"时也执行 `LoseAllAuthorizedLanes`，等于每个 tick
     撤销一次软件车道，held 住的 MANUAL 姿态永远活不过一个 tick。改为**仅当跟踪帧
     确实是新帧**（`route.Epoch/Revision` 与帧不符）时才抢占。
   - `NeuralifeDemoController`（`NeuralifeDemoController.cs:272-310`）：授权软件车道是
     输入**源**而非一次性命令，路由器会丢弃停止提交的车道——松开滑杆后姿态会回弹。
     补上"保持姿态流"（每 tick 一次，同一帧内不重复提交），并用单调修订号折进
     时间戳（`StampFor`）满足车道"时间戳严格递增"的要求。
   - `NeuralifeDemoController.SubmitWrist`（`:243-258`）：原实现提交手腕姿态时顺带
     提交了 `OpenControls()`，等于把手指重置为张开。改为沿用当前关节值。
   - 可见性单一权威（`ControllerHandPair.cs:173-181` / `FirstPersonWrist.cs:108`）：
     展示层在无跟踪时会隐藏手部视觉根；若该侧已有准入的软件车道，会与路由的写入
     目标打架（rig 掉出激活层级 → 写入被拒）。改为：**已准入车道的一侧保持可渲染**，
     但只影响可见性，不改变 `PoseSource` 上报，也不产生任何跟踪/接触权威。
   - 测试侧缺陷（非生产行为变更）：EditMode 下 `AddComponent` 不触发 `Awake`，
     授权 fixture 显式连接 `Host.inputRouter`；R19 旧测试 `Has.Count` 作用于数组，
     改为 `Has.Length`；JSON 浮点 `0.01f` 序列化为 `0.009999999776482582`，
     断言改为匹配实际表示；授权 PlayMode fixture 关闭 `FirstPersonWrist` 视觉根
     并显式抬高两只手（否则展示层隐藏使写入不可能）；批量模式下帧长短于 60 Hz，
     命令合成器按秒限速，骨架角度断言改为"限时等待收敛"而非固定 8 帧。
   - 演示状态面板需要的只读诊断属性加到单一执行器和 Host：
     `CurrentBindingCount` / `HasPendingTarget` / `TotalTargetCommits` /
     `GraspCoordinator` / `HostPhysicsStep`；不新增写入口。
3. **键盘候选**：只移植 `Scripts/H12/{KeyboardBoardMeshBuilder,KeyboardContactBridge,
   KeyboardContactIngress,KeyboardLab,KeyboardLabSceneDriver}.cs` 五个可视化/布局/
   输入组件（从 `327fe92` 原样取出，不覆盖 Host/Router/Stage2）。没有移植其
   场景、`GLM-H12-021Tests` 或任何输入来源仲裁。UI 明确标记
   “Keyboard Prototype · software/manual input”。

合并后检查项：Stage 2 物理执行链存在 ✅；授权输入仍走单写入链 ✅；旧
DEVICE/INFERENCE/ASSISTANCE 路径保留 ✅；未重复创建接触/物权代码 ✅；
无两个同名或同职责组件 ✅（见第 6 节审计）。

## 3. 统一演示入口

- 场景：`Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity`
  （由 `NeuralifeDemoHubBuilder` 在 Editor 中生成，已加入 EditorBuildSettings）
- 控制器：`Assets/VirtualHand/Experiments/PhysicalGrasp/NeuralifeDemoController.cs`
- 场景本身只含相机 + 控制器；生产链由已有
  `PhysicalGraspLab.unity` 在运行时 **additive 加载**：单一 Host / Router /
  Driver / contact state machine / coordinator / mapper / executor / labs。
- Stage 2 驱动不加载第二个场景：在同一 lab 对象上 `AddComponent<InHandManipulationLabDriver>()`，
  `Initialize()` 复用现有 physicalLab / contactDriver / executor / palmRecorder。

### 四种模式

| 模式 | 驱动方式 | 严禁事项 |
|---|---|---|
| Joint Control | `Host.TryAuthorizeSoftwareInput(Manual)` → `TrySubmitAuthorizedInput` → Router → Composer → `HandRigDriver.ApplyRoutedControls`；左右手各 20 通道、手腕 XYZ/旋转、自然姿态、保存/恢复 | 不直接 `SetControls`、不改骨骼 Transform；不宣称手动模式能自由抓取 |
| Physical Grasp Replay | 现有 `PhysicalGraspLabDriver`，12 种软件回放（FinePinch / 立方体搬运 / 圆柱 / 左右手交接 / 释放掉落 / 失追恢复 / 质量摩擦对照等） | 不新建第二套抓握系统 |
| In-Hand Manipulation Replay | 现有 `InHandManipulationLabDriver`，14 种场景（平移/球/圆柱/立方体旋转/Finger gaiting/换指/重抓/滑移恢复/失追恢复/腕驱动负对照等） | 继续使用同一个 PhysicalGraspExecutor |
| Keyboard Prototype | H12 定位式接触 ingress + 26 键几何，按 NEURALIFE 软件 probe 逐步输入，显示 Down/Hold/Up 与文本 | 不直接追加字符到文本框；不宣称十指打字 |

模式切换统一执行（`NeuralifeDemoController.cs:183-211`）：撤销 grant → 停止两个 lab 的自动回放
→ `ResetLab()` → `executor.ReleaseAll()`（清掉 pending target）→ 切换键盘根可见性 →
重置键盘步数。**不重载场景、不重建生产链。**

切换完成后、进入模式之前必须先认领输入归属（`NeuralifeDemoController.cs:124-140`，
R20 输出归属裁决 A，见本目录 `DECISION-REQUEST.md` §8）：

- `JointControl` → `ClaimTrackedRouteForManual()`（`:221-242`）：
  `PhysicalGraspLabDriver.DeactivateOwnedReplaySource()` 只摘除**本 Lab 自己注册的**
  回放源（`ContactGraspLabDriver.cs:536-557` → `VirtualHandHost.TryDetachTrackedSource`
  `:268` 只在 `ReferenceEquals` 且非 measured 时才摘），随后断言
  `Host.AttachedTrackedSource == null`（`:257`），再签发 MANUAL grant。若路由属于外部源或可信
  DEVICE，`TryDetachTrackedSource` 返回 false → **拒绝进入**，绝不全局清空。
- 两个回放模式 → `ClaimTrackedRouteForReplay()`（`:244-256`）：
  `ActivateOwnedReplaySource()`（`ContactGraspLabDriver.cs:561`）重新认领同一份源并换新流时钟
  （避免 `ManualHandStreamClock` 的时钟反转拒绝），再由场景 `ResetLab()` 预热。

这条不变量是必须的：`ContactGraspLabDriver.Initialize()` 无条件
`host.SetTrackedSource(_source)`（`ContactGraspLabDriver.cs:503`），而 Router 语义是
"accepted tracked frame 优先于软件回退"（`HandInputRouter.cs:234`）。只把
`PhysicalGraspLabDriver` 设为 `externalExperimentControl = true` 或 `enabled = false`
**不会**摘掉源，MANUAL 车道会每个 tick 被合法抢占，最终骨骼输出永远不归 MANUAL。

演示者操作说明、状态面板字段释义与对外口径红线见本目录 `DemoHubGuide.md`。

### 模块调用关系

```
MANUAL / REPLAY / DEVICE / INFERENCE / ASSISTANCE
        └─ VirtualHandHost → HandInputRouter (唯一准入 + 单一 tick 写入)
              ├─ JointCommandComposer (per-side) → HandRigDriver.ApplyRoutedControls
              └─ Intent → HandSynergyInputProvider → HandSynergyDecoder
FingerContactStateMachine (确认事件)
        └─ BimanualGraspCoordinator (唯一物权) → GraspConstraintCommandMapper
              └─ PhysicalGraspExecutor (唯一 ConfigurableJoint 物理执行)
PhysicalGraspLabDriver ↔ InHandManipulationLabDriver (同一 Host/Executor)
KeyboardLabSceneDriver / KeyboardContactBridge → KeyboardContactIngress → KeyboardTextBuffer
```

## 4. 测试证据

本节只给结论摘要；**逐格数字与逐条失败明细以 `TestSummary.md` 为准**，该文件由
`Tools/Summarize-TestEvidence.ps1` 从 XML 自动生成（幂等，禁止手改数字）。

所有数字来自真实 Unity Editor batchmode 运行，原始 XML / 日志 / 复跑参数保存在
`evidence/R20/test-results/`（`<tag>.xml`、`<tag>.log`、`<tag>.run.json`），
由 `Tools/Run-UnityTests.ps1` 生成，可原样复跑。早期批次（`playmode-all`、`final-*`
等）保留在 `TestSummary.md` 的"已被取代"区块，只存档不参与结论。

| 运行 tag | 平台 | 过滤 | 结果 | 结论 |
|---|---|---|---|---|
| `v2-editmode` | EditMode | 全程序集 `Neuralife.VirtualHand.Tests` | 659 / 659 | 通过（裁决 A 未改公共 API，未重跑） |
| `v2-r19-physics` | PlayMode | `PhysicalGraspPhysicsPlayModeTests` | 7 / 7 | 通过（裁决 A 不触碰 Executor/Joint，未重跑） |
| `v3-r19-scene` | PlayMode | `PhysicalGraspLabScenePlayModeTests` | 2 / 2 | 通过 |
| `v3-authorized` | PlayMode | `AuthorizedManualIngressPlayModeTests` | 4 / 4 | 通过（含设备抢占/撤销/恢复） |
| `v3-stage2` | PlayMode | `InHandManipulationLabScenePlayModeTests` | 11 / 12 | 1 项历史既有失败，未变 |
| `v3-demo-hub` | PlayMode | `R20DemoIntegrationPlayModeTests` | 6 / 6 | 全部通过（含 Joint Control 骨骼） |

未绿项（逐条，不做笼统表述）：

1. `FingerTransfer_RebasesOnceAndKeepsOneBinding`（`v3-stage2`）——
   手指交接时出现第二个绑定，违反"单 owner / 单 binding"。**历史既有**：
   已在干净基线 `d4b1692` 的独立 worktree 上复现，与 R20 合并无关。
   独立的 trace verifier 在同一场景报同一违约
   （`R19_STAGE2_TRACE_FAILURE: continuous transfer did not preserve one owner,
   Joint and binding`），两套互不依赖的检测指向同一缺陷。本轮不修。

已收敛项（原 `v2-demo-hub` 的未绿项）：

2. `JointControlAuthorizedInputMovesRealElenaBone` —— **已通过**（`v3-demo-hub`）。
   根因不是车道缺陷，而是**输出归属没定义**：`ContactGraspLabDriver.Initialize()`
   无条件把回放源挂到 Host 上，而 Router 语义是"accepted tracked frame 优先于软件
   回退"，软件 MANUAL 车道因此永远拿不到最终输出。
   裁决采用"模式级输入互斥"（A），在 `NeuralifeDemoController.EnterMode` 里
   于授权前摘除本 Lab 自有回放源、回放模式前重新认领。
   裁决全文与最小重跑集合见 `evidence/R20/DECISION-REQUEST.md` §8。
   **注意**：`v2` 批次里记录的 `ProductionWrites=12` 只能说明 `FinalOutput` 车道
   历史上发布过，不能说明这些发布属于 MANUAL；该数字不作为通过证据。

四个模式的**入口**已证，且四模式行为本轮全部有独立证据（`v3-demo-hub` 6/6）：
Hub additive 拉起唯一生产链；四模式均可进入且全程 Host / Router / Composer /
Executor / DemoController 各 1 个；键盘按 NEURALIFE 逐步输出；
Stage 2 回放满足"单 object 单 host step 至多一次 relative-target commit"；
物理回放在批处理时间缩放下仍到达一条被接受的抓握命令（`acceptedSeq>0`）；
Joint Control 的授权 MANUAL 输入经单一写者驱动了真实 Elena 骨骼。

trace 校验：`evidence/R19-stage2/verify_stage2_traces.ps1` 输出保存在
`evidence/R20/trace-verify/stage2-traces.log`。该脚本遇到首个违约即抛出并中止
（退出码 1），因此本轮只得到"FingerTransferRegrasp 违约"这一条结论；其余场景的
覆盖由 `v3-stage2`（11/12）与 `v3-r19-scene` 提供，不能声称"14 场景全部通过"。

## 5. 冗余审计

见本目录 `RedundancyAudit.md`：9 个单例责任的 `file:line`、6 条反证检索式（含 0 命中
项）、与 R19 历史审计的差异，结论为"未发现双写入口 / 双接触机 / 双执行器"。

注意区分两个同名文件：R19 历史审计在
`Assets/VirtualHand/Experiments/PhysicalGrasp/RedundancyAudit.md`，本轮审计以它为基线做
增量核对，不覆盖它。

## 6. 已知限制 / 不可宣称项

- 本轮不含 PICO 真机、完整十指打字、手动控制自动生成物理接触/抓握、
  FreeHandSandbox、双手装配、工具操作、Stage 3–6。
- 软件 MANUAL/REPLAY 输入不得显示为 DEVICE；DEVICE 必须经过
  `SetTrackedSource(..., trustedDevice: true)` 的可信设备路径。
- 物理抓握是 `SOFT_CONFIGURABLE_JOINT_APPROXIMATION` 的 Unity 仿真，
  不是真实握力、临床或设备测量；键盘文本来自软件 probe/手动授权路径，
  不是实测手指输入。
- 冻结协同基 JSON 仍由研究侧/Codex 提供（`HandSynergyBasis.LoadJson`），
  本分支不含新的用户数据。
- 展示层在无跟踪时会 `SetActive(false)` 生产 hand root；已授权软件车道在写入
  tick 内自行拉起对应 rig，且该侧保持可渲染（单一可见性权威）。该行为只覆盖
  "该侧存在已授权车道"的情形，不改变 `PoseSource` 上报，也不存在第二套可见性
  或接触仲裁。
- 模式级输入互斥（裁决 A）只保证"同一时刻只有一个输入源"，**不是** per-side
  来源管理：`SetTrackedSource` 仍是全局来源，摘/挂同时作用于双手。未来若要
  "左手 DEVICE、右手 MANUAL"的混合模式，需单独设计 per-side tracked source。
- 若 Host 上挂的不是本 Lab 的回放源（例如可信 DEVICE），Joint Control **会拒绝进入**
  而不是抢占；这是刻意行为，不是故障。
- 手指交接单绑定缺陷（第 4 节第 1 条）本轮不修复，属 R19 阶段 2 的
  既有缺陷，需要单独一轮处理。
