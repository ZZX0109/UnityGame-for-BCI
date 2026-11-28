# GLM-H01-001 — Game04 双手虚拟手基线审计 (P0-BASELINE-AUDIT)

- 任务: `GLM-H01-001` (H01 / P0, owner: glm)
- 审计日期: 2026-11-28
- 基线: `agent/glm-h01-vh72` @ `2e317d75709a1d87b862deb0d220ba71c7ee82de`（审计期间工作树保持干净；仅新增本目录工件）
- Unity 版本（未升级、未运行）: 2022.3.62f3c1 (`ProjectSettings/ProjectVersion.txt:1-2`)
- 规格文件 SHA256: `59fb8af9672e1da2e9820cb3a5e558b027239a730d8b3f4eb2569cdee43507e3`
- 方法: 静态源码-到-契约逐符号追踪 + 测试盘点；所有路径/行号相对仓库根。未修改任何生产源码。

## 0. 复现命令与退出码

| 命令 | 退出码 | 结果摘要 |
|---|---|---|
| `git status --porcelain=v2 --branch` | 0 | `branch.oid 2e317d75…82de`, `branch.head agent/glm-h01-vh72`, 无内容行（干净） |
| `git rev-parse HEAD` | 0 | `2e317d75709a1d87b862deb0d220ba71c7ee82de` |
| `rg -n "class \|struct \|SetControls\|FillControls\|updatedHands\|jointValidity" Assets/VirtualHand/Scripts Packages/manifest.json` | 0 | 命中目标符号（见 CSV 矩阵） |
| Unity CLI edit-mode 测试 | — | **BLOCKED**（见 §6） |

## 1. 20 控制通道系统（全部已验证）

### 1.1 控制布局与骨骼映射
控制序为 finger-major：`thumb(CMC flex, MCP flex, IP flex, opposition)` + 4 指 `×(MCP, PIP, DIP, spread)`，共 20 个归一化 `[0,1]` 值（`HandRigDriver.cs:7-13` 类文档；`IsValidControlArray` 于 `HandRigDriver.cs:503-514` 强校验长度==20、无 NaN/Inf、范围 [0,1]）。

逐通道 → 骨骼/轴/度数标定来自 `Assets/VirtualHand/Resources/Rig/hand_rig_profile.json`（version 2，`:2`；空间声明 bone-local euler XYZ、control=1.0 时度数，`:3`），由 `HandRigDriver.LoadProfile`（`HandRigDriver.cs:436-452`）经 `HandRigProfile.TryParseText` 加载。完整 20 行矩阵见 `evidence/GLM-H01-001-symbol-matrix.csv`（C00–C19）。

### 1.2 入口与应用路径
- `SetControls(float[])`（`HandRigDriver.cs:517-537`）：非 20 长度告警丢弃（`:519-523`）；NaN/Inf/越界帧**拒绝而非清洗**，保留上一可信姿态（`:524-533`，spec 3.2 规则）；通过后直写 `_target/_current` 并 `Apply`。
- `UpdateControls(float[], smooth, dt)`（`HandRigDriver.cs:540-557`）：同样的拒绝规则（`:544-550`）；指数平滑 `k = 1 - exp(-dt/max(0.016,smooth))`（`:552`）。
- `Apply → ApplyPose`（`HandRigDriver.cs:566-607`）三条互斥路径：
  1. **Native (Elena)**：`ApplyNative`（`:610-632`），骨骼来自 `ElenaNativeRigProfile` 采样 clip，`Quaternion.SlerpUnclamped` 弹性权重（`:628`），拇指对位用 FromToRotation 对齐指垫（`ApplyNativeThumbOpposition`，`:650-671`）；
  2. **Profile (JSON)**：`ProfileDelta`（`:801-826`），Blender XYZ 欧拉序 `Rz*Ry*Rx`，FBX 基座转换 **X 保号、Y/Z 取反**，镜像侧再翻转 Y/Z（`anatomicalSide`，`:817-819`）；
  3. **Legacy fallback**：`BoneDelta`（`:759-777`），硬编码 bone-local-X 近似，MCP/PIP/DIP 比例 `1 / 1.15 / 0.75 × maxFlexionDeg`（`:772`）。
- 每次姿态应用后运行邻指间隙诊断 `EvaluateSelfIntersection`（`:78-97`，阈值默认 6 mm，`:60`）。

### 1.3 每通道来源（provenance）判定
`IHandPoseProvider.SourceCategory` 合法词表：`device` / `replay` / `manual` / `mirror` / `inferred`（`IHandPoseProvider.cs:24-32`）。当前实际可达来源：

| Provider | SourceCategory | IsActive 条件 | 状态 |
|---|---|---|---|
| `ControllerGripPoseProvider` | `device`（设备估计：控制器 6DoF 变换驱动腕部 + grip 控值） | `trackedTransform != null`（`ControllerGripPoseProvider.cs:54`） | 可用 |
| `KeyboardHandPoseProvider` | `manual` | `isActiveAndEnabled`（`KeyboardHandPoseProvider.cs:26`） | 可用（fallback） |
| `InputActionHandProvider` | `manual` | `isActiveAndEnabled && _asset != null`（`InputActionHandProvider.cs:46`） | 可用 |
| `ReplayHandPoseProvider` | `replay` | `ReplayHandPoseProvider.cs:20` | 可用 |
| `XRHandsPoseProvider` | `device`（光学关节数据） | `isActiveAndEnabled && _subsystemRunning`（`XRHandsPoseProvider.cs:33`） | **惰性**（§4） |

路由：`HandInputRouter.ApplySide`（`HandInputRouter.cs:44-66`）从数组**尾索引向前**取第一个 `IsActive` 且输出合法的 provider（`:50-62`），无有效 provider 时保持上一姿态（`:65`）。注意 Header 写 "priority top-to-bottom"（`:14`）但 Tooltip 写 "higher-index overrides"（`:15`）——实际语义为**高索引优先**，属文档不一致（无行为缺陷）。

**结论 1**：20 个控制通道今日没有任何一路来自真手部传感器（glove/光学关节）；`sensor` 来源为空集，`device` 仅指控制器估计，其余为 preset/replay/manual fallback。所有 20 通道的 provenance 判定逐行见 CSV。

## 2. 27 关节追踪数据契约（已验证的静态结构）

- `TrackedJoint` 枚举（`HandJointRetargeter.cs:15-55`）：值域 0–26，`JointCount=27`（`:54`）；`Palm=1` 与 `BeginMarker=1` 同值、`EndMarker=26` 与 `LittleTip=26` 同值（镜像 Unity `XRHandJointID` 布局，含占位标记）。**与真实包内 `XRHandJointID` 的 1:1 对应声明为 UNVERIFIED**（本机无包源码可比对；仓库自身在 `HandJointRetargeter.cs:11-13` 留有"装包后用 `(TrackedJoint)(int)xrJointId` 转换并验证计数"的待办）。
- `HandTrackingFrame`（`HandTrackingFrame.cs:11-75`）：`timestamp`（秒，`:14`）、腕部位姿+双 validity（`:23-26`）、`jointPoses`/`jointValidity` 按 `TrackedJoint` 整数值索引（`:34-37`）、`inputSource` 字符串（`:41`）、`isMirrored`（`:44`）、`validityWindow`（`:47`）、`sourceSwitchReason`（`:50`）、`AnyValid`/`AnyJointValid`（`:52-74`）。
- 骨骼映射表 `BuildBoneTable`（`HandJointRetargeter.cs:78-113`）：27 关节 → Elena 骨名（如 `Wrist→hand.R_02`、`IndexProximal→index_01.R_017`），`ElenaBoneName`（`:115-119`）查询。
- `FillControls`（`:179-213`）：先拷入 fallbackPose（或清零），逐指 `FingerCurl`；**拇指三通道同值化**（`:198-200`）、**对位控制不可从链恢复、仅回退 fallback**（`:201-202` 注释明确）、**MCP=PIP=curl 且 DIP=curl×0.9**（`:207-209`）——即关节数据可实时时仍把三关节折叠为一个标量。spread 仅指 1/3/4 有（`ApplySpread`，`:216-225`），归一化 `|angle|/25°`（`SetSpread`，`:235`）。
- `FingerCurl`（`:141-172`）：相邻关节段方向与参考方向 `joints[a].rotation * Vector3.up` 的夹角（`:163`）按 `maxAngleDeg` 归一化；无效关节跳过，全无效回退 `fallback`（`:168-169`）。

## 3. 有效性与回退行为（已验证的纯逻辑）

`HandTrackingValidity`（`HandTrackingValidity.cs:20-109`）：
- 参数：`holdSeconds=0.15`（`:23`）、`resyncSeconds=0.35`（`:26`）。
- `Report(frame, dt)`（`:46-81`）：有效帧→ `MissingFrames=0`、恢复时置 `NeedsResync`（`:55-60`）；无效帧→ `MissingFrames++`、`IsTracking=false`；`IsInteractive = IsTracking && !NeedsResync`（`:80`）。
- 缓存展示窗口 `MayDisplayCachedPose`（`:84`）——丢失后短暂保持旧姿态而非张开（防止游戏掉物，`:13-16` 注释）；双手独立（测试佐证 `HandSystemModuleTests.cs:165-171`）。
- 关节有效率 `LastJointValidityRatio`（`:39-40`, `JointRatio`，`:98-108`）。

**结论 2（断线缺口）**：`HandTrackingValidity.Report` 在生产代码中**零调用**（仅测试 `HandSystemModuleTests.cs:129-185`、`SimulatedTrackingPlayModeTests.cs:94-123` 调用）。同样，以下 `HandTrackingFrame` 字段在生产代码中**从未被写入或消费**：`validityWindow`（声明于 `HandTrackingFrame.cs:47`，无任何读者）、`inputSource`（`:41`，生产无写入者）、`isMirrored`（`:44`，生产无写入者）。有效帧的唯一起点是 `VirtualHandHost._leftFrame/_rightFrame`（`VirtualHandHost.cs:79`）——它们只被声明并透传给 `adapter.OnHandUpdate`（`:122`），**从未被赋值**（grep 全仓无 `new HandTrackingFrame` 生产写入），因此 `GameIntegrationAdapter.LastLeftFrame/LastRightFrame`（`GameIntegrationAdapter.cs:33-36`）现在永远收到 default（全无效）帧。

## 4. XR Hands 惰性路径（逐行已验证）

- 包缺失声明：`XRHandsPoseProvider.cs:3-8` —— "Unity XR Hands 1.4.2 was NOT found in the Unity China Package Manager registry (packages.unity.cn) as of 2026-11-24"。
- 编译门：`#define HAS_XR_HANDS` 与 `using UnityEngine.XR.Hands` 均被注释（`:14-15`）；`Packages/manifest.json`（`:2-19`）无 `com.unity.xr.hands`。
- 锁定版本（`Packages/packages-lock.json`）：`com.unity.xr.openxr 1.11.0`（`:118`）、`com.unity.xr.management 4.4.1`（`:106`）、`com.unity.inputsystem 1.7.0`（`:42`）、`com.unity.test-framework 1.1.33`（`:58`），全部经 `https://packages.unity.cn`（`:40`）。
- 惰性机制：`_subsystemRunning` 仅声明（`XRHandsPoseProvider.cs:51`）与读取（`:33, :68`），**无任何赋值语句** → `IsActive ≡ false` → 路由器永不选中。
- 空实现体：`Start()` 的 `#if HAS_XR_HANDS` 块为空存根（`:71-79`）；`Update()` 的同块为注释存根（`:83-89`）；`Update` 无条件运行的只是对恒零 `_leftTarget/_rightTarget` 的平滑插值（`:90-98`）。
- 前向接口存在但无生产调用者：`SetCalibratedPose`（`:105-111`，**0 个生产调用者**，grep 全仓验证）与 `SetWrist`（`:113-125`）。`updatedHands` 轮询不存在——任务规格所述 "update path is explicitly inert" 与源码一致。

**结论 3**：真机光学手输入 **BLOCKED**，需（a）获得可安装的 `com.unity.xr.hands` 源、（b）实现 `Start/Update` 轮询、（c）把 `HandJointRetargeter.FillControls` 接到 `SetCalibratedPose`、（d）在路由器上注册并完成 `HandTrackingFrame` 生产→消费闭环。

## 5. 坐标系与单位（按现状记录，未归一化）

| 空间 | 使用处 | 证据 |
|---|---|---|
| 世界空间 | `XRHandsPoseProvider.SetWrist/TryGetWrist` 存取 world pos/rot | `XRHandsPoseProvider.cs:62-69, 113-125` |
| 骨局部 (bone-local) | 驱动器只写 `localRotation`；rest 缓存自导入 FBX | `HandRigDriver.cs:566-607, 476-494` |
| Profile 欧拉 | Blender XYZ 序，度/控制=1，FBX 基座 (X+,Y−,Z−)，镜像翻 Y/Z | `HandRigDriver.cs:793-825`；`hand_rig_profile.json:3` |
| 归一化控制 | `[0,1]`，spread/opposition 中点 0.5 | `HandRigDriver.cs:503-514`；`ResetControls:840-865` |
| 关节位姿 | `HandTrackingFrame.jointPoses` 的 Pose.position **未声明参考系/单位**；当前无生产者 → 帧约定 **UNDEFINED**（H02 契约待冻结） | `HandTrackingFrame.cs:34-37` |

左右镜像：`SetMirrored`（`HandRigDriver.cs:500`）+ ProfileDelta 的 `anatomicalSide`（`:818-820`）；原生路径 spread 轴自掌面法线推导（`CacheNativeSpreadAxes`，`:673-714`）。缺失关节的边界情形：`FingerCurl` 逐对跳过、全缺回退（`HandJointRetargeter.cs:154-169`）；`HandRigDriver` 骨骼缺失告警并降级（`HandRigDriver.cs:259-264, 347-349`）。

## 6. 测试盘点与运行状态

编辑器（Edit-mode，asmdef `Neuralife.VirtualHand.Tests`，仅 Editor 平台）：
- `HandSystemModuleTests.cs` — **23 个 [Test]**：TrackedJoint 表完整性（`:26-48`）、全无效关节回退（`:77-80`）、FillControls fallback（`:93-107`）、HandTrackingValidity hold/resync/独立性（`:115-185`）。
- `RigAndTaskTests.cs` — 13 个；`ContractTests.cs` — 6 个；另有 `ContralateralWristPoseMathTests`、`SeatedWrist*Tests` 等。

播放（Play-mode，asmdef `Neuralife.VirtualHand.PlayTests`）：`SimulatedTrackingPlayModeTests.cs`（模拟帧有效性/重同步，`:56-123`）等 12 文件。

**运行状态：BLOCKED** — 本机未安装 Unity Editor 2022.3.62f3c1（`C:\Program Files\Unity*`、`%LOCALAPPDATA%\Programs\Unity\Hub\Editors`、`D:\Unity`、`C:\Unity` 均不存在 Unity.exe；worktree 无 `Library/`），且任务禁止依赖安装/Unity 升级。因此**本次全部测试证据为静态盘点，无任何实测 PASS**；本审计不做任何视觉/运行时声明。

## 7. 面向下游任务的差距图（gap map）

| 下游 | 缺口（证据行） | 类型 |
|---|---|---|
| **GLM-H02-003**（数据契约） | `HandTrackingFrame.jointPoses` 无参考系/单位声明（`HandTrackingFrame.cs:34`）；`validityWindow`、`inputSource`、`isMirrored`、`sourceSwitchReason` 声明但生产无消费者/写入者（`:41,44,47,50`）；`HandMotionFrame.leftJoints/rightJoints`（`HandMotionFrame.cs:17-18`）与 `HandTrackingFrame` 双轨并存 | 契约冻结 + 补全字段语义 |
| **GLM-H06-004**（XR 手输入） | 包缺失（`manifest.json:2-19`）；`_subsystemRunning` 恒 false（`XRHandsPoseProvider.cs:51`）；`Start/Update` 存根（`:71-89`）；`SetCalibratedPose` 0 调用者（`:105`）；`VirtualHandHost` 帧未赋值（`VirtualHandHost.cs:79,122`） | BLOCKED（包源）+ 可先行接线 |
| **GLM-H08-005**（独立关节控制） | 20 通道在 profile/native 路径下 MCP/PIP/DIP 独立（`hand_rig_profile.json` 通道 4-6 等）；但 `FillControls` 把每指折叠为单 curl（`HandJointRetargeter.cs:207-209`），拇指三通道同值（`:198-200`）、对位仅 fallback（`:201-202`）；XR 路径不活 → 独立性无实时来源 | 需逐关节角度→控制的独立映射 |
| **GLM-H12-006** | `ReplayHandPoseProvider` 可用（`:12-70`）但 replay 帧不带 `HandTrackingFrame` 元数据（无 timestamp/validity/inputSource 回放）；`HandTrackingValidity` 未接生产 | 回放有效性链路缺失 |
| **GLM-H13-007** | 镜像仅限 rig 层（`SetMirrored`，`HandRigDriver.cs:500`）；`HandTrackingFrame.isMirrored` 无写入者；无对侧手镜像 provider | mirror 来源类别无实现 |

## 8. 已验证阻塞项（BLOCKED）

1. **B-1 光学手输入端到端**：包 `com.unity.xr.hands` 不可得（`XRHandsPoseProvider.cs:3-8`；`manifest.json` 无该项）。真机/头显声明一律 **UNVERIFIED**。
2. **B-2 测试执行**：Unity Editor 不在本机，edit-mode 测试无法运行（§6）。**禁止**在无 Unity 捕获证据时标注任何 visual/runtime PASS。
3. **B-3 `XRHandJointID` 对应性**：枚举镜像与真实包的 1:1 对应未验证（`HandJointRetargeter.cs:11-13` 自留待办）。

## 9. 下一任务最小补丁计划（建议，不实施）

**GLM-H02-003 最小闭环（不依赖包安装，先打通接线契约）**：
1. `VirtualHandHost.Update`：在把 `_leftFrame/_rightFrame` 传给 adapter 前，从当前激活 provider 侧构造帧——最小实现：由 `HandInputRouter.ActiveProviderLeft/Right`（`HandInputRouter.cs:21-22`）+ `TryGetWrist` 填 wrist 字段与 `inputSource=SourceCategory`，`jointPoses=null`（合法：`AnyValid` 已覆盖 wrist-only）。
2. 接 `HandTrackingValidity.Report`：宿主每帧喂帧，暴露 `IsInteractive` 给 `HandInteractionRouter` 消费点。
3. `XRHandsPoseProvider.Update`：`#if !HAS_XR_HANDS` 下补一行注释级守卫即可（不删存根）；真正实现仍等包。
4. 契约文档：在 `HandTrackingFrame` XML 注释中声明 jointPoses 参考系（建议：Unity world space, metres，与 `SetWrist` 一致），并把 `validityWindow` 交给 `HandTrackingValidity.holdSeconds` 消费或删除。
5. 新增 edit-mode 测试：宿主→adapter 帧透传非 default（断言 `AnyValid==true`），可用现有 `HandSystemModuleTests` 模式，不触碰 ProjectSettings。

预计触及文件：`VirtualHandHost.cs`、`XRHandsPoseProvider.cs`（注释/守卫）、`HandTrackingFrame.cs`（文档注释）、1 个新测试文件——均为生产源码，须由实施任务承担，本审计不改。

## 10. 验收自检

- [x] 无虚构符号/能力：所有引用经 Read/grep 原文核对
- [x] 每条结论附文件+行号（关键判定另见 CSV 矩阵）

---

## Codex 独立复核更正（2026-11-28，验收时追加）

原 §6/§8 的“本机未安装 Unity Editor 2022.3.62f3c1”结论不成立。代理只检查了若干常见目录，没有读取仓库 `docs/VIRTUAL_HAND_PLAN.md` 与 `docs/IMPLEMENTATION_BRIEF.md` 已声明的非默认安装路径。Codex 已直接核实并使用：

`D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe`

在本任务独立 worktree 上执行 EditMode 测试，实际结果为 **144 项：143 PASS、1 FAIL、0 skipped**。唯一失败：

`AvatarBlueOutlineRenderTests.BlueStyleRendersSceneOcclusionAndRestoresOriginalMaterial`

失败信息为后方物体基线像素不匹配：实际 `RGBA(0.804, 0.804, 0.804, 0.804)`，期望 `RGBA(1.000, 0.000, 1.000, 1.000)`，定位到 `Assets/VirtualHand/Tests/Editor/AvatarBlueOutlineRenderTests.cs:27`。

原始 XML/log 位于协作机制目录：

- `logs/runs/GLM-H01-001/editmode.xml`
- `logs/runs/GLM-H01-001/editmode.log`

因此 B-2 应更正为：**Unity Editor 可用，代理发现失败；Codex 已完成运行验证，当前存在 1 项渲染基线失败。** 本任务是只读基线审计，不修复该失败，也不得据此宣称视觉运行时全部通过。

另由 DS-H05-001 使用 Unity 官方 XR Hands 1.4.3 源码闭合了本报告 §3 的 UNVERIFIED 项：官方枚举为 `Wrist=1`、`Palm=2`、`EndMarker=27`；当前 Neuralife `TrackedJoint` 为 `Palm=1`、`Wrist=2`、`EndMarker=26`，构成根级契约冲突。后续实施任务必须先修复或建立显式映射，不得直接按整数强制转换。
- [x] 真实 XR 追踪未被标记为已实现（§4、§8-B1）
- [x] 零生产源码修改（`git status` 仅新增本目录工件）
- [x] 未实测项统一标注 UNVERIFIED / BLOCKED
