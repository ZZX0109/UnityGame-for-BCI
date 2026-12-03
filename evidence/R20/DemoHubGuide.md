# NeuralifeDemoHub 演示操作指南

> 场景：`Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity`（已加入 EditorBuildSettings）。
> 本指南只描述**软件演示能力**。所有标为软件/手动的内容不得对外表述为设备或真实测量（见第 6 节"不要这样说"）。

## 1. 打开与启动

1. Unity 2022.3.62f3c1 打开本仓库工程。
2. 双击打开 `Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity`（或加入 Build 后从构建启动）。
3. 按 Play。场景只含主相机 + `NeuralifeDemoController`；控制器在 `Start()` 里 additive 加载 `PhysicalGraspLab.unity`（NeuralifeDemoController.cs:76-86），把既有生产链（Host / Router / Composer / 接触状态机 / 协调器 / 映射器 / 执行器）完整带入，**不会创建第二套实现**。
4. 左上角出现 "Neuralife R20 · Unified Technical Demo" 面板即为加载成功；若显示 `[lab not loaded]`，检查 `PhysicalGraspLab.unity` 是否在构建列表中。

## 2. 四种模式

面板第二行显示当前 Mode；四个按钮可直接切换。

| 模式 | 做什么 | 你会看到 | 驱动方式（内部） |
|---|---|---|---|
| **JointControl** | 左右手各 20 个滑杆控制关节，加手腕 XYZ/姿态 | 滑杆拖动 → 点击 "Apply … 20 channels" → Elena 手部骨骼实时跟随 | 授权 MANUAL 车道：`TryAuthorizeSoftwareInput` → `TrySubmitAuthorizedInput` → Router → Composer → `HandRigDriver.ApplyRoutedControls`（唯一 Rig 写入）。**绝不直接 `SetControls` 或改骨骼 Transform** |
| **PhysicalGraspReplay** | 12 种软件回放：FinePinch、立方体搬运、圆柱、左右手交接、释放掉落、失追恢复、质量摩擦对照等 | 物体被软约束抓起、搬运、释放、交接 | 复用 `PhysicalGraspLabDriver` 的 REPLAY 流程，Unity 物理仿真 |
| **InHandManipulationReplay** | 14 种掌内操作场景：平移/球/圆柱旋转/Finger gaiting/换指/重抓/滑移恢复/失追恢复/腕驱动负对照等 | 手指在掌内推动物体（每物理步最多一次目标提交） | 复用 `InHandManipulationLabDriver`，与 Physical 模式共用**同一个** `PhysicalGraspExecutor` |
| **KeyboardPrototype** | 26 键几何键盘 + 定位式接触输入，逐字母输入 "NEURALIFE" | 点按 "Type next letter" 后探针按下对应键，文本框逐字增加，显示 Down/Hold/Up | H12 定位式接触 ingress；**software/manual** 标注，非十指打字 |

Joint Control 面板附加按钮：`Natural / open pose`（恢复自然张开）、`Save pose` / `Restore saved pose`（姿态记忆）、`Apply wrist pose (both hands)`（手腕 XYZ 滑杆，±0.2 m）。

## 3. 统一状态面板字段含义（DrawStatePanel）

面板底部 `--- state ---` 起的每一行（NeuralifeDemoController.cs:407-430）：

| 字段 | 含义 |
|---|---|
| `L: … R: …` | 左右手当前输入车道快照：来源（MANUAL/REPLAY/…）、`ep=` 授权 epoch、`rev=` 帧修订号、`refusals=` 最近拒绝原因；`inactive` 表示无活跃授权 |
| `Object owner: …` | 物体物权（哪只手 / 哪个物体 id，`none` = 无持有），来自 `GraspCoordinator.TryGetOwner` 只读查询 |
| `Binding generation: …` | 执行器当前活跃物理绑定（约束）数量 |
| `Physics step: …` | 执行器物理步单调序号（每 Host 物理步 +1） |
| `Pending target: True/False` | 是否存在待提交的相对目标（每步最多提交一次的"球"里有没有货） |
| `Target commits: …` | 最近一次被接受的相对目标提交**序号**（单调递增，来源 `LastAcceptedCommandSequence`）。注意这不是"累计次数"，只增不减地反映执行器已推进到第几号命令 |
| `Joints: hand 40 / physics N` | 双手 rig 关节通道数与场景中 `ConfigurableJoint` 数量对照 |
| `Keyboard text: …` | 键盘模式当前已输入文本（其他模式下与上方文本框一致） |

## 4. 模式切换时发生的动作

点击任一模式按钮即调用 `EnterMode` → `ClearModeState()`（NeuralifeDemoController.cs:162-185），顺序固定：

1. **撤销授权**：`Host.RevokeAuthorizedInput(_grant)` —— 旧 grant 立即失效，
   Router 同时清掉该侧的软件最终输出（撤销与清理是同一个动作）；
2. **停两个 lab 的自动回放**：`StopAutoDemo()` + `ResetLab()`（Physical 与 InHand 各自）；
3. **清物理残留**：`executor.ReleaseAll()` —— 所有绑定与 pending target 清空，无陈旧目标存活到新模式；
4. **重置键盘 probe**：键盘根对象仅键盘模式可见，`ResetSession()` 后重新注入 "NEURALIFE" 计划。

清场之后，**进入任一模式前先认领输入归属**（R20 输出归属裁决 A）：

- 进 `JointControl`：`DeactivateOwnedReplaySource()` 摘掉该 Lab 自己注册的回放源，
  并断言 `Host.AttachedTrackedSource == null`，然后才签发 MANUAL grant。
  若 Host 上挂的不是本 Lab 的源（例如可信 DEVICE），**拒绝进入**而不是清空它。
- 进两个回放模式：`ActivateOwnedReplaySource()` 重新认领同一份回放源并换新流时钟，
  再按场景重启回放并预热。

再进入新模式（授权成功则显示 `authorized MANUAL (both hands, 20 channels) · lab replay source detached`，被拒则显示 `authorization refused: <原因>`）。**任何切换都不会重载场景、不会重建生产链。**

> 为什么需要这一步：`ContactGraspLabDriver.Initialize()` 会无条件
> `host.SetTrackedSource(_source)`，而 Router 的语义是"accepted tracked frame
> 优先于软件回退"。只把 `PhysicalGraspLabDriver` 关掉（`enabled=false` 或
> `externalExperimentControl=true`）**不会**把源从 Host 上摘掉，软件 MANUAL
> 车道就会每个 tick 被合法抢占，最终骨骼输出永远不归 MANUAL。

## 5. 键盘模式的能力边界

- 键盘是**原型**：26 键几何 + 定位式接触 ingress，逐字符输入由软件 probe 驱动（"NEURALIFE" 9 个字母逐步执行）。
- 文本来自 ingress 的确认事件序列，**不允许**直接向文本框追加字符（演示代码中无此路径）。
- 无并行十指、无真实手指传感器、无打字速度宣称。UI 全程标注 `software/manual input`。

## 6. 不要这样说（对外口径红线）

- ✗ 把屏幕上的 MANUAL/REPLAY 车道说成 **DEVICE**（设备）输入 —— DEVICE 只能来自 `SetTrackedSource(…, trustedDevice: true)` 的可信设备路径。
- ✗ 把 Unity 仿真抓握/掌内操作说成**真实握力、临床测量或力量反馈** —— 全部物理是 `SOFT_CONFIGURABLE_JOINT_APPROXIMATION` 软约束近似。
- ✗ 把键盘原型说成**十指打字**或"盲打速度"——它一次只走一个定位探针。
- ✗ 宣称 PICO 真机、自由抓握沙箱、双手装配、工具操作、Stage 3–6 —— **均不在本轮范围**。
- ✗ 说"手动模式能自由抓取" —— Joint Control 只驱动关节姿态，不产生物理抓握。
