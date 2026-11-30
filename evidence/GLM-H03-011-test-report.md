# GLM-H03-011 — 无包依赖可注入 26 关节源接缝（P1-XR-SOURCE-SEAM）

- 任务：`GLM-H03-011`（H03 / P1 / P0优先级，owner: glm）
- 执行日期：2026-11-30
- 基线：`agent/glm-h03-source-seam` @ `441de465208e50324afc7b3ff8788e85331baf9e`（隔离干净 worktree）
- 任务规格 SHA256：`0b19295bdcc7b01d2dae39a10d243b2303b7be1b58b2211275f64731a6205a2b`
- Unity：2022.3.62f3c1（`D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe`，未升级）
- 路由：`new-provider/glm-5.3-flash`，最高推理档位
- 领取方式：60 分钟 GLM 周期会话按 Codex 派发消息 `MSG-GLM-H03-011-DISPATCH-20261130` 领取（黑板 v28→v29）

## 1. 起点：接手未提交的中间态

接手时 worktree 已有上一轮留下的未提交实现（`ITrackedJointSource` / `TrackedJointSample` / `XRHandsPoseProvider` +46 行接缝、12 个测试、targeted 证据 XML）。核验该证据发现 **targeted 12 项中 2 项失败**（与 Codex 派发消息"finish the seam"一致）：

| 失败测试 | 现象 | 根因 |
|---|---|---|
| `InvalidIds_AreDropped_FromFrameAssembly` | 26 有效 + 4 哨兵的 30 元素数组 → 整帧 0 有效 | `BuildFrame` 守卫 `samples.Length != JointCount` 直接返回空帧 |
| `MissingJoint_IsMarkedInvalid_OthersUnaffected` | 缺 id 5 的 25 元素数组 → 整帧 0 有效 | 同上 |

测试语义与规格一致（edge_cases 要求 missing joint / ID 0/27/out-of-range 被**丢弃**而非毁掉整帧；metrics 要求 0 sentinel accepted）。**判定：实现缺陷，修实现不改测试。**

## 2. 修复

`TrackedJointSourceSeam.BuildFrame`（`Assets/VirtualHand/Scripts/Runtime/Tracking/TrackedJointSample.cs`）：

- 原：`if (samples == null || samples.Length != JointCount) return frame;` —— 短数组/含哨兵的数组整体报废。
- 现：仅 `samples == null` 直接返回空帧；长度不再作为丢弃条件，逐样本经 `TryGetJointIndex` 校验，非法 id（0/27/负数/越界）只跳过该样本，缺关节保持 `jointValidity=false`，其余关节不受影响。
- 文档注释同步更新（null 整帧拒绝；短数组/哨兵只降级受影响关节）。

## 3. 交付物（全部为新增文件 + 1 处既有文件接缝修改）

| 文件 | 内容 |
|---|---|
| `Assets/VirtualHand/Scripts/Runtime/Tracking/ITrackedJointSource.cs` | 可注入源接口：`Timestamp` / `IsRunning` / `TryGetJoints(side, out samples[26])`；样本按官方 id-1 索引，缺关节 `IsValid=false` |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/TrackedJointSample.cs` | `TrackedJointSample` 结构体 + `TrackedJointSourceSeam` 静态类：`TryGetJointIndex`（1..26 → 0..25，0/27/负数/越界拒绝）与 `BuildFrame`（组帧 + Wrist=1 位姿提升） |
| `Assets/VirtualHand/Scripts/Runtime/Tracking/XRHandsPoseProvider.cs` | 仅追加接缝：`SetSource` / `UpdateFromSource` / `GetFrame`；既有更新路径与公共字段零改动 |
| `Assets/VirtualHand/Tests/TrackedJointSourceTests.cs` | 12 个 EditMode 测试（fake source，无任何包安装） |
| `evidence/GLM-H03-011-targeted.xml`、`GLM-H03-011-full.xml`、两份 Unity 日志 | 测试证据 |

## 4. 测试结果（本轮全部重跑）

| 套件 | 结果 | 退出码 |
|---|---|---|
| Targeted（`TrackedJointSourceTests`） | `Passed` total=12 passed=12 failed=0 | 0 |
| 全量 EditMode | `Passed` total=165 passed=165 failed=0（基线 153 + 新增 12，零回归） | 0 |

## 5. 规格符合性核对

- [x] 可注入 26 关节源接缝 + 帧生产者（`SetSource`/`UpdateFromSource`/`GetFrame`）
- [x] 官方 ID 显式转换：Wrist=1、Palm=2 … LittleTip=26；Invalid=0 / EndMarker=27 / 负数 / 越界一律拒绝，0 哨兵入帧
- [x] 缺关节降级单关节有效性，不毁整帧；左右手独立（独立帧数组，无交叉污染）
- [x] 源停止（`IsRunning=false`）→ 不更新、旧帧保留（stale frame preserved）
- [x] `HandTrackingFrame` 公共字段零改动（契约 spot check 测试）
- [x] 未安装 XR Hands/XRI/MediaPipe/Ultraleap；provider 无包时保持 `IsActive=false`（BLOCKED/UNVERIFIED 不变）
- [x] `DEVICE_ESTIMATE` 仅在源声明时出现；无任何设备/真实力语义声明
- [x] 单一本地 commit；未 push/merge；未改主工作树；未装依赖

## 6. 迭代记录（诚实披露）

- 接手时 2/12 失败（见 §1）；修复 `BuildFrame` 长度守卫后 12/12。
- 跑测试前发现上一轮 batchmode Unity 残留进程（PID 32684，10:44 启动持有项目锁），taskkill 后重跑；本轮两次运行均干净退出。
- 上一轮的 targeted 证据 XML 被本轮终跑覆盖；失败态证据在本报告 §1 表格中如实转述。

## 7. Commit

见下方 git log（本文件写入后追加的单一提交）。回滚方式：`revert` 该孤立提交。

## 8. 返工轮（Codex review → REWORK → 本轮修复）

### 8.1 打回缺陷（Codex 独立 diff 审查，两项均成立）

1. **`UpdateFromSource` 忽略 per-hand `TryGetJoints` 布尔**：旧实现 `any |= Try(...)` 后仅以 `samples != null` 判断摄入——源返回 false 但带非 null 旧样本时会误摄入陈旧数据。
2. **溯源硬编码**：帧的 `inputSource="device"`、`trackingOriginId="source-seam"` 为硬编码，违反规格 `DEVICE_ESTIMATE only when source declares it`——设备标签在源未声明时被伪造。

### 8.2 修复（TDD：先失败测试，后实现）

- 接口 `ITrackedJointSource` 新增源声明溯源：`TrackingOriginId`、`InputSource`（透传语义，consumer 不得替换）。
- `UpdateFromSource`：per-hand 布尔为唯一摄入依据（false 即整手跳过，与样本是否为 null 无关）；帧溯源逐字透传源声明值，零硬编码；`HandTrackingFrame` 公共字段未动。
- 新增 2 测试：`PerHandFalse_NonNullStaleSamples_AreNotIngested`（敌对 fake 右手 false+非null）、`FramesCarrySourceDeclaredProvenance_NotHardcoded`。
- fakes 同步实现新成员（`fake-origin` / `synthetic-fake`）。

### 8.3 TDD 失败验证（旧实现 + 新测试）

`evidence/GLM-H03-011-rework-fail.xml`：`total=14 passed=12 failed=2`——恰好两个新测试失败（`result="Failed"`），旧 12 项全过，证明测试确实捕获两项缺陷；修复后转绿。

### 8.4 返工后终跑

| 套件 | 结果 | 退出码 |
|---|---|---|
| Targeted（14 项） | 见 §8.5 终版数据 | 0 |
| 全量 EditMode | 见 §8.5 终版数据 | 0 |

（终版数字见下方追加行。）

## 9. 返工后终版测试数据（终跑后回填）

- Targeted：`result="Passed" total=14 passed=14 failed=0`，退出码 0（`evidence/GLM-H03-011-targeted.xml`）
- 全量：`result="Passed" total=167 passed=167 failed=0`（基线 153 + 接缝 14，零回归），退出码 0（`evidence/GLM-H03-011-full.xml`）
- 提交：按 Codex 指令 amend 同一孤立分支提交（`agent/glm-h03-source-seam`，见 git log 首行哈希）
