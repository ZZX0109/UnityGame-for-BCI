# GLM-H03-020 rework 2 报告

**审查来源**: MSG-GLM-H03-020-REWORK-R1（ERROR，2026-12-03 00:59）
**worktree**: `glm-h03-020`，r1 基线 @8ca71a1
**路由**: new-provider/glm-5.3-flash max，0 CNY

## 五点审查意见逐条闭环

1. **条件编译的真实 wrapper**：新增 `XRHandJointIdMapper.cs`——
   - `XRHandJointID` 枚举（XR Hands 1.4.x 布局：Unspecified=0、Hand=1、Wrist=2、指链 3..31、EndMarker）；
   - `MapToOfficialId`：**显式映射表**（Hand/Wrist 交换逐字拼写、24 关节 1:1、全部 marker/越界 → -1），无算术别名；
   - `XRHandSubsystemWrapper` 仅在 `#if HAS_XR_HANDS` 下编译（真 XRHandSubsystem 事件适配器，`updatedHands` → 官方 id 快照，含子系统事件时钟）；dormant 构建引用零包类型。
2. **双时钟分离**：观测时间（子系统事件钟，`LatestObservationTimeSeconds`）与评估时间（调用方提供）分开；`TryGetJoints(side, out, evaluationTimeSeconds)` 在 `evaluation - observation > window` 时真拒绝（Stale 测试先拒后收）。
3. **Infinity 拒绝**：构造器抛 ArgumentOutOfRangeException（Inf/NaN/负）。
4. **Start 校验 origin**：调用方声明的 origin 必须与子系统自身声明一致，不一致拒 Start（dormant、可重试、不消耗会话槽）。
5. **stop/loss/dormant fail-then-pass**：子系统中途停止 = 类型化拒绝（实为 r2 发现的真实缺陷并修复）；丢手 = 拒绝后确定性恢复；dormant 经 never-running stub 钉死。

## 结果

- 定向 EditMode **11/11 绿**，exit 0（`evidence/GLM-H03-020-r2.xml`，sha256 `ee67b94086b2571b5d6f2f9a3e065eaa36f1e1b018b242d9f8b1f6341eeff825`）
- 迭代（诚实）：2 次编译错误（wrapper 双分支缺接口成员；dormant 私有构造 vs 测试 new()）→ 10/11（真缺陷：子系统停止后返回陈旧重复——补实时 IsRunning 检查）→ 11/11。全部 XML/log 保留。

## 局限

真包/真设备路径仍未验证（包不可得，HAS_XR_HANDS 未定义）——wrapper 的正确性由结构审查保证，运行验证属未来门。无设备/人体声明；无 push/merge/装依赖；单 commit。
