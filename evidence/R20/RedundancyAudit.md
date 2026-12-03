# R20 统一演示冗余审计（块 2 只读审计）

> 审计对象：worktree `r20-demo-integration`，分支 `codex/virtual-hand-r20-demo-integration`，基线 `d4b1692` + 工作区未提交改动（2026-12-03 11:30 前后读取）。
> 方法：只读源码检索 + 场景/组件归属核对；不出补丁。所有行号基于当前工作区状态（含块 1 未提交改动），已提交内容与工作区的一致性由块 1 提交时保证。
> 历史审计：`Assets/VirtualHand/Experiments/PhysicalGrasp/RedundancyAudit.md`（R19）可引用，本轮不覆盖它。

## 1. 单例表（责任 → 唯一实现）

| 责任 | 唯一实现（file:line） | 唯一创建/写入入口 | 调用方（file:line） |
|---|---|---|---|
| Host（生产链根） | `Scripts/Runtime/Integration/VirtualHandHost.cs:26` | 场景 `PhysicalGraspLab.unity` 中唯一挂载；演示控制器只 `FindObjectOfType`（`Experiments/PhysicalGrasp/NeuralifeDemoController.cs:100`），从不 AddComponent | NeuralifeDemoController.cs:100-105；ContactGraspLabDriver.cs:503 |
| 输入路由（唯一准入+每 tick 单写） | `Scripts/Runtime/Input/HandInputRouter.cs:238` | 场景内 Host 引用 `inputRouter`；`FirstPersonHandPrefabBuilder.cs:28-31`（Editor 预制体构建，非运行时） | Host.cs:134,287；Router 内部 tick 路由 :722-726 |
| Rig 写入 | `Scripts/Runtime/HandRigDriver.cs:533`（`ApplyRoutedControls`，internal，writer 参数校验） | 仅 Router 调用，见反证 R1 | Router.cs:822,882,907,986 |
| 组合器（per-side） | `Scripts/Runtime/Control/JointCommandComposer.cs:216` | `HandInputRouter` 内部 `new JointCommandComposer`（Router.cs:334），随 Router 单例存在 | Router.cs 组合路径 |
| 接触状态机 | `Scripts/Runtime/Interaction/FingerContactStateMachine.cs:30` | 仅 `VirtualHandHost` 字段初始化 `new FingerContactStateMachine()`（Host.cs:96） | Host 接触确认路径 |
| 双手抓握协调器（物权） | `Scripts/Runtime/Interaction/Grasp/BimanualGraspCoordinator.cs:218` | 仅 `VirtualHandHost` 字段初始化 `new BimanualGraspCoordinator()`（Host.cs:89） | Host.cs:419（TryGetOwner 门面）；NeuralifeDemoController.cs:417（只读 UI） |
| 约束映射器 | `Scripts/Runtime/Interaction/Grasp/Preview/GraspConstraintCommandMapper.cs:17` | 仅 `ContactGraspLabDriver` 构造 `new GraspConstraintCommandMapper(_commandSink)`（ContactGraspLabDriver.cs:513）；该 driver 是 `PhysicalGraspLab.unity` 的子组件（PhysicalGraspLabDriver.cs:299 `GetComponentInChildren`），随场景单例存在 | PhysicalGrasp / InHand 两 lab 经 contactDriver 复用（InHandManipulationLabDriver.cs:355） |
| 物理执行器 | `Scripts/Runtime/Interaction/Grasp/Physics/PhysicalGraspExecutor.cs:187` | 场景唯一挂载，仅 Editor 场景构建器 `PhysicalGraspLabBuilder.cs:50` AddComponent（非运行时） | PhysicalGraspLabDriver.cs:313；NeuralifeDemoController.cs:102 |
| 掌内 lab 驱动 | `Experiments/PhysicalGrasp/Stage2/InHandManipulationLabDriver.cs:45` | 运行时唯一 AddComponent 点在演示控制器（NeuralifeDemoController.cs:145），挂在**同一** lab 对象上并复用 contactDriver/executor（:354-358），不建第二链 | NeuralifeDemoController.cs:147-151 |
| 键盘输入（H12 移植） | `Scripts/H12/KeyboardContactIngress.cs:22` 等 5 文件 | 演示控制器 `EnsureKeyboard()` 运行时构建唯一 `R20_KeyboardPrototype` 根（NeuralifeDemoController.cs:263-296） | NeuralifeDemoController.cs:154-157 |

## 2. 反证检索（检索式 → 命中）

每条给出实际执行的经典检索式（`grep -rn --include=*.cs`，仓库 Assets/ 下）与命中归类。**0 命中显式写出。**

- **R1 是否存在第二处 Rig 写入（`ApplyRoutedControls`/`SetControls`/`ApplyControls`）？**
  - `ApplyRoutedControls`：5 命中 = 1 处定义（HandRigDriver.cs:533）+ 4 处调用，全部在 HandInputRouter.cs:822/882/907/986。**无第二写入方。**
  - `SetControls`：生产代码命中 26 处，全部位于**非演示链**的旧系统（ReplayController、TaskController、HandJointLab 诊断、Editor 构建器）。演示链文件（NeuralifeDemoController / PhysicalGraspLabDriver / InHandManipulationLabDriver / H12/*）**0 命中**——控制器注释"不调用 SetControls"与代码一致。
- **R2 是否存在第二个 `FingerContactStateMachine` 实例化点或第二套 Down/Held/Up 判定？**
  - 生产代码 `new FingerContactStateMachine`：1 命中（Host.cs:96）。其余命中全在 Tests/。第二套判定检索 `PendingDown|PendingUp` 于 Scripts/H12、Experiments/PhysicalGrasp：0 命中。键盘的 Down/Hold/Up **文本显示**来自 KeyboardContactIngress 的接触事件消费（KeyboardContactIngress.cs:22），无独立判定逻辑。
- **R3 是否存在第二处 `ConfigurableJoint` 创建 / 第二个 `PhysicalGraspExecutor`？**
  - `AddComponent<ConfigurableJoint>`：1 命中（PhysicalGraspExecutor.cs:1510）。`new ConfigurableJoint`：0 命中。
  - executor 类声明 1 处；运行时 AddComponent 0 处（唯一 AddComponent 在 Editor 场景构建器）。
- **R4 是否存在第二处物权（ObjectId）归属判定？**
  - `TryGetOwner` 生产命中 3 处 = 协调器定义（BimanualGraspCoordinator.cs:238）+ Host 门面（Host.cs:419）+ 演示 UI 只读消费（NeuralifeDemoController.cs:417）。`ClaimObject|RequestOwnership`：0 命中。归属判定逻辑唯一。
- **R5 键盘移植是否引入输入仲裁或第二套接触判定？**
  - `AuthorizedHandInput|Arbiter|arbiter` 于 `Scripts/H12/`：**0 命中**。键盘 5 文件只含几何/桥接/ingress/文本缓冲，仲裁全部在 Router。
- **R6 场景加载路径是否可能出现两个 Host？**
  - `LoadSceneAsync` additive 唯一入口在 NeuralifeDemoController.cs:78（`PhysicalGraspLab.unity`），且以 `FindObjectOfType<PhysicalGraspLabDriver>(true) == null` 为前置条件（:76）；`LoadSceneMode.Single` 的 R20 测试加载会先卸载旧场景。Hub 场景本身只含相机+控制器（NeuralifeDemoHubBuilder.cs:25-31），无第二 Host 挂载点。**结论：正常与边界路径均不可能出现两个 Host。**

## 3. 与 R19 历史审计的差异

- **新增**：授权手动输入车道（Router 的 grant/epoch/revocation 生命周期，Router.cs:567,642）；Host 的 `ApplyEnabled(false)` → `RevokeAllAuthorizedInput()`（Host.cs:287）；统一演示入口（NeuralifeDemoController 四模式）；`PhysicalGraspExecutor` 只读诊断属性（:286-292）。
- **撤销**：无。R19 审计的结论（单 executor、单协调器、授权前不建 Joint）本轮全部保持成立。
- **改写**：R19 审计的"per-finger contact 由 Host 持有"在本轮扩展为"Host 持有且演示层只读"——演示控制器对协调器仅调用 `TryGetOwner`（UI 显示），无写入路径。

## 4. 发现

本轮**未发现**双写入口、双接触机或双执行器。两处需要说明而非缺陷的事实：

- **`GraspConstraintCommandMapper` 的实例化点位于 ContactGraspLabDriver 而非 Host**（ContactGraspLabDriver.cs:513）。这**不是**第二套映射：ContactGraspLabDriver 是 `PhysicalGraspLab.unity` 场景内的子组件（PhysicalGraspLabDriver.cs:299 通过 `GetComponentInChildren` 复用），Physical 与 InHand 两个 lab 驱动共享同一 mapper 实例。若未来任何人给 ContactGraspLabDriver 第二实例化路径（如新建独立场景），才会构成双映射风险——本轮不存在该路径。
- **`VirtualHandHost.TryDetachTrackedSource` 不是新的输入入口，而是准入的前置条件**（Host.cs:268）。它不写骨骼、不产帧，只在"当前挂的确实是调用方自己的源且非可信设备"时把源摘掉；任何不满足该前置的调用一律返回 false。它减少并存源，不增加写者。配合的 `DeactivateOwnedReplaySource`/`ActivateOwnedReplaySource`（ContactGraspLabDriver.cs:536,561）只改"源是否挂在 Host 上"，不改变 Router 的仲裁顺序。

（以上全部为只读结论；未修复任何问题，因为未发现问题。）
