# GLM-H12-101 — Keyboard Lab：A–Z 键位几何、指尖位置映射及文本组件（LONG-TERM-V112-101）

> **Rework 6（kimi-k3 审查后）刷新**：本报告数据以实际实现为准 —— 冻结键距 **19 mm**（不是早期草稿的 18 mm）、episode 事件模型、定向 **KeyboardLabTests 17/17** + **KeyboardLabSceneWiringTests 2/2**。旧版报告中的 "18 mm / Aim→Confirm 两段式 / 10-10" 描述已作废。

- 任务：`GLM-H12-101`（H12 / P0，owner: glm）；worktree `agent/glm-h12-101` @ 当前 HEAD（r5 基础 9e6250e + r6 接线提交）
- 路由：`new-provider/glm-5.3-flash` max，零成本
- Worktree：`C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h12-101`（独立、干净）

## 实现

`Scripts/H12/KeyboardLab.cs`（纯 C# 核心）+ `KeyboardContactIngress.cs`（场景调用方）+ `KeyboardLabSceneDriver.cs`（场景事件源）+ `Scenes/VirtualKeyboardLab.unity`（真实场景资产）：

1. **`KeyboardLab` 静态布局**：QWERTY A–Z 三行键位（10/9/7 键），**19 mm 冻结键距**（`VirtualKeyboardGeometry` 规范接缝，微米单位内部精度），行间半键距错位；8 指标准盲打映射；`KeyCenterMeters`/`TryGetCandidate`/`FingertipProbe` 为唯一定位入口。
2. **`KeyboardTextBuffer`**：episode 感知事件缓冲——Down 携带 episodeId/键名/指尖位置/授权位，规范接缝重分类、身份不一致计 missed；重复 episode 幂等；同指活跃 episode 拒绝覆盖；Up 携带 episode 身份，陈旧 Up 计 staleUp 且不触碰文本。
3. **`KeyboardContactIngress`**（MonoBehaviour）：场景与缓冲之间独占 episode 生命周期——`HandleContactDown/Up` 是唯一入口，缓冲私有，直接注字符不可能。
4. **`KeyboardLabSceneDriver`**（MonoBehaviour，rework 6 新增）：具体化的事件源（替代审查指出的幽灵类型 `VirtualKeyboardLabSceneBuilder`）——默认计划 = 26 字母 × 标准手指，探头置于键心（冻结 19 mm 合同），经 ingress 的 HandleContactDown/Up 驱动。
5. **`Scenes/VirtualKeyboardLab.unity`**（rework 6 新增）：真实场景资产；KeyboardBoard GameObject 序列化持有 KeyboardContactIngress（GUID b01347bd…）与 KeyboardLabSceneDriver（GUID 7c1f4a2e…）组件，board/ingress 交叉引用全部以 fileID 解析——**Ingress GUID 在序列化资产中引用数 = 2（从 0 上来）**。

## 结果（r6 实测）

- 定向 EditMode `Neuralife.VirtualHand.Tests.KeyboardLabTests` **17/17 PASS**（独立复跑与 kimi-k3 复核一致）。
- 新增 `Neuralife.VirtualHand.Tests.KeyboardLabSceneWiringTests` **2/2 PASS**：
  - `R6_Scene_ReferencesIngressAndDriver_NoOrphanGuids`：场景加载、双组件在场、driver.board/ingress 序列化引用非空且指向同一 ingress；
  - `R6_DriverPlan_ConfirmsAllLetters_ZeroMissed`：driver 执行 26 步计划 → confirmed=26、missed/duplicate/staleUp=0、缓冲文本恰为 "ABCDEFGHIJKLMNOPQRSTUVWXYZ"。
- 场景接线计数：`grep KeyboardContactIngress GUID Assets --include=*.unity → 1 个场景文件命中`（v951 要求的"至少一个场景经 Host 确认事件流连接"达成）。

## 审查缺陷闭环（kimi-k3 review-20261202）

| 缺陷 | 处置 |
|---|---|
| 0 个 .unity/.prefab/.asset 变更、Ingress GUID 0 引用 | 新增 VirtualKeyboardLab.unity + .meta，序列化 m_Script 直接持有 Ingress/Driver GUID |
| 幽灵类型 VirtualKeyboardLabSceneBuilder 不存在 | 类型具体化为 `KeyboardLabSceneDriver`（真实组件 + 场景在场）；两处类文档改为引用真实类型 |
| report.md 陈旧（18mm/Aim-Confirm/10-10） | 本报告全面刷新为 19 mm / episode 模型 / 17+2 实测 |

## 局限

headless batchmode 无视觉渲染证据（按规格 visual 项不适用）；探头计划是脚本化演示源，非实测手部数据；场景不含 26 键网格渲染体（几何合同由 `VirtualKeyboardGeometry` 纯代码承载并在测试中断言）。

## Commit

r6 单一本地提交（场景 + driver + 测试 + 本报告刷新）。回滚：revert 该提交。
