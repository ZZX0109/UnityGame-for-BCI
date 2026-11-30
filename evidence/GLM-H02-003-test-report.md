# GLM-H02-003 — Game04 关节 ID 契约修复 (P1-JOINT-ID-CONTRACT)

- 任务: `GLM-H02-003` (H02 / P1, owner: glm)
- 执行日期: 2026-11-30
- 基线: `agent/glm-h02-joint-contract` @ `4bd39bc7e761c7a97de7baed3afb9d2843d5c855`（开工时工作树干净）
- 任务规格 SHA256: `529ace80f7499177dfbc86c5c9104cc72d86d13ab182828378c5eac5e4ae7aca`
- Unity: 2022.3.62f3c1（`D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe`，未升级）
- 路由: `new-provider/glm-5.3-flash`，最高推理档位
- 禁止项: 全部接受并遵守（无 XR Hands 包安装、无依赖安装、无坐标/滤波/物理/键盘改动、未触碰主工作树、未 push/merge）

## 1. 改动摘要

### 1.1 `TrackedJoint` 枚举修正（HandJointRetargeter.cs）

| 符号 | 旧值（错误） | 新值（官方 XR Hands 1.4.3） |
|---|---|---|
| `Wrist` | 2 | **1** |
| `Palm` | 1 | **2** |
| `LittleTip` | 26 | 26（不变） |
| `EndMarker` | 26（与 LittleTip 同值别名） | **27**（独立哨兵） |
| `Invalid` | 0 | 0（不变） |
| `JointCount` | 27 | 27（不变：真实关节存储仍为 0..26 共 27 槽） |
| `BeginMarker` | 1（与 Palm 同值别名） | **删除**（官方枚举无此成员；仓库内无消费者，grep 验证） |

### 1.2 新增显式转换边界（HandJointRetargeter.cs）

- `TryFromOfficialXRJointId(int, out TrackedJoint)`：官方 ID 1..26 逐值检查后转换（26/26 实测）；Invalid=0、EndMarker=27、负值与越界一律拒绝并返回 `Invalid`，绝不静默别名。
- `TryFromLegacyJointId(int, TrackedJointIdLayout, out TrackedJoint)`：**显式版本化**旧布局转换。调用方必须声明 `TrackedJointIdLayout.LegacyPalmFirstV1`（修复前 Palm=1/Wrist=2 布局）；仅交换 ID 1↔2，3..26 原样通过，哨兵/越界拒绝。任何其他版本声明（含当前官方布局 `OfficialXRHandsV143`）一律拒绝——旧记录不可能被静默当成新布局。
- 新增枚举 `TrackedJointIdLayout { LegacyPalmFirstV1 = 1, OfficialXRHandsV143 = 2 }`。
- 常量 `FirstRealJointId=1`、`LastRealJointId=26` 供范围检查复用。
- `ElenaBoneName`/`ChainOf`/骨名表、20 控制通道、坐标与位姿数据全部未动；左右手身份与关节 ID 保持正交（转换函数为纯整数值函数）。

### 1.3 测试（HandSystemModuleTests.cs）

新增 9 个 `JointIds_*` 测试：官方布局断言、26/26 全量转换、往返恒等、Wrist/Palm 显式断言、哨兵与越界拒绝（含 int.MinValue/int.MaxValue）、EndMarker 不可索引存储、旧版转换仅交换 1/2（-2..30 全值域对照）、版本声明强制、旧 26→LittleTip 而非 EndMarker。`HandSystemModuleTests` 合计 32 个测试。

## 2. 命令与退出码

| 命令 | 退出码 |
|---|---|
| `git status --porcelain=v2 --branch` / `git rev-parse HEAD` | 0（基线 4bd39bc，干净） |
| 首次 targeted 运行（带 `-quit`） | 0，但 **未执行测试、未产出 XML**（见 §5 局限） |
| targeted 重跑（无 `-quit`，testFilter `Neuralife.VirtualHand.Tests.HandSystemModuleTests`） | 0 |
| 全量 EditMode 套件 | **2**（存在失败测试时的预期码；唯一失败为已知基线项） |

## 3. 测试结果

### 3.1 Targeted（HandSystemModuleTests）

`test-run result="Passed" total="32" passed="32" failed="0" skipped="0"` — **32/32 PASS**，含全部 9 个新契约测试。

### 3.2 全量 EditMode

`test-run result="Failed(Child)" total="153" passed="152" failed="1" skipped="0"` — **152/153 PASS**。

基线（H01 审计，Codex 运行）：144 项 143 PASS / 1 FAIL。本任务新增 9 测试后 153 项：152 PASS / 1 FAIL。**唯一失败**：

`AvatarBlueOutlineRenderTests.BlueStyleRendersSceneOcclusionAndRestoresOriginalMaterial`
失败信息：`Actual=RGBA(0.804, 0.804, 0.804, 0.804), expected=RGBA(1.000, 0.000, 1.000, 1.000)`

与 H01 审计记录的预存像素基线失败**逐字一致**（后方物体基线像素不匹配，`Assets/VirtualHand/Tests/Editor/AvatarBlueOutlineRenderTests.cs:27`）。**该失败与本任务无关**——本任务不触碰任何渲染/材质/轮廓代码；0 新增回归。

## 4. 工件与原始证据路径

| 工件 | 路径 |
|---|---|
| 本报告 | `evidence/GLM-H02-003-test-report.md`（仓库内） |
| Targeted XML | `C:\Users\Ait\Desktop\Neuralife\logs\runs\GLM-H02-003\targeted-editmode.xml` |
| Targeted log（成功运行） | `C:\Users\Ait\Desktop\Neuralife\logs\runs\GLM-H02-003\targeted-editmode2.log` |
| Targeted log（首次无输出运行） | 同目录 `targeted-editmode.log`（留档佐证 §5） |
| 全量 XML | `C:\Users\Ait\Desktop\Neuralife\logs\runs\GLM-H02-003\full-editmode.xml` |
| 全量 log | `C:\Users\Ait\Desktop\Neuralife\logs\runs\GLM-H02-003\full-editmode.log` |

## 5. 局限

1. **首次 targeted 运行无输出**：`-runTests` 与 `-quit` 组合在首启导入场景下于测试执行前退出（退出码 0、无 XML）。去掉 `-quit` 重跑后正常；两次日志均已留档。本任务测试结果以重跑为准。
2. **渲染基线失败未修复**：`AvatarBlueOutlineRenderTests` 预存失败超出本任务范围（禁止项：不改无关模块），单列如上，不伪装通过。
3. **无真机/包内验证**：官方 `XRHandJointID` 整数值引用 Codex 对 XR Hands 1.4.3 源码的核验（H01 审计收尾节），本任务按规格视为权威，未安装包复核。
4. **PlayMode 套件未运行**：规格仅要求 EditMode targeted + 全量 EditMode；`SimulatedTrackingPlayModeTests` 仅按 `JointCount` 定长数组（未变），不受布局修正影响。

## 6. 验收自检（对照 spec.acceptance）

- [x] 实际路由 `new-provider/glm-5.3-flash`，最高推理档位
- [x] Wrist=1 / Palm=2 / LittleTip=26 显式且有测试
- [x] EndMarker=27 与 Invalid=0 无法索引真实位姿存储（27 ≥ JointCount=27，范围检查拒绝）
- [x] 旧存储/回放数据无静默重释——版本化转换器强制显式声明 LegacyPalmFirstV1
- [x] Task-targeted 测试全过（32/32）
- [x] 全量 EditMode 无新增失败（唯一失败为预存基线，已单列）
- [x] 无依赖/包安装、无 Unity 升级、无 push/merge、未触碰主工作树
