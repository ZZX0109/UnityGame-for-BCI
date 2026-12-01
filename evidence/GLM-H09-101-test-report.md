# GLM-H09-101 测试报告

**任务**: 拇食/多指捏取、三指、侧捏和圆柱/球形/钩状抓握场景（P1, LONG-TERM-V112-101）
**基线**: 8c053ab；worktree `glm-h09-101`（agent/glm-h09-101）
**运行时间**: 2026-12-01 14:06:26Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH09101Tests`）：**10/10 通过**（exit 0）
- XML SHA-256：`05ad07d363b294af2dcc453de86afdd3ae5139486286cad8e2c00a0847aacf1d`

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/H09/glm-h09-101.cs` | `GLMH09101Runtime`（场景层）+ `GraspObjectFixture`（尺寸/形状兼容性）+ `GraspShape`（Pinch/LateralPinch/Tripod/PowerCylinder/PowerSphere/Hook）+ `GraspAttemptLog` |
| `Tests/GLMH09101Tests.cs` | 10 个确定性 EditMode 测试 |

## 复用边界（规格核心要求）

- **只消费既有 `BimanualGraspCoordinator`**（accepted H09 共享 owner）：接触确认、抓取权威、双手交接全部走既有路径，本任务零改动共享代码。
- `GraspLabGeometry` 在冻结基线 8c053ab 不存在（R16 aec8202 工件），未虚构引用；形状兼容性由 task-owned `GraspObjectFixture` 确定性编码（pinch ≤6cm、tripod ≤12cm、power ≥3cm、hook ≥1.5cm）。
- ASTRA-DEV（H09-151 matcher，REVISION 状态）审阅：其 geometry-sidecar 建议针对 H09-151 且尚未定稿，本任务未采用；hook 识别通过注册"四指（无拇指）"策略实现，配合场景层形状分类。
- 场景层不产生任何 Down/Up/Cancel（无 ghost terminal）；失败判定使用显式分母（per (hand,object) live finger set）。

## 场景覆盖

1. 拇食捏取（小圆柱 5cm）→ Pinch 成功
2. 三指 Tripod + 整手 PowerCylinder（大圆柱 9cm，含释放再抓取）
3. 球形夹具 4 指环绕 → PowerSphere 分类
4. 卡片夹具拇食捏 → LateralPinch（夹具声明 lateral）
5. 钩状：四指无拇指携带横杆 → Hook
6. 尺寸不容：2cm 球做 power wrap → shape_not_allowed 失败日志（不阻塞权威获取，场景层记录）
7. 单指试钩横杆 → no_policy_satisfied 失败日志
8. 握持中丢 tracking → cancelled 释放路径
9. 双手独立对象同时抓取
10. 重复 Up 不产生 ghost terminal

## 关键实现决策

- **组合升级原位更新**: 协调器在满 2 指时即发 `GraspAcquired`（Pinch），后续指头并入以 `GraspMaintained(reason=GraspCompositionChanged)` 携带全指集发出；runtime 在原日志行上升级形状与成功性（一个 episode = 一条日志），而非追加重复行。
- **Hook 策略注册**: 协调器 GraspMode 枚举无 hook 成员，注册"Index+Middle+Ring+Little 全要求"策略（Mode=Power），分类时按参与指集（无拇指）重分类为 Hook；策略表 hook 在前防止被宽松策略吞并。

## 边界说明

- 无 .Time/.Input；无依赖安装；无 push/merge；共享 grasp/contact 路由零改动。
- 度量为确定性场景日志（synthetic/replay），非真实力或真实硬件声明。
