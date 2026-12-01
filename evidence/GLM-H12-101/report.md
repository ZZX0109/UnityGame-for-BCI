# GLM-H12-101 — Keyboard Lab：A–Z 键位几何、指尖位置映射及文本组件（LONG-TERM-V112-101）

- 任务：`GLM-H12-101`（H12 / P0，owner: glm）；基线 `agent/glm-h12-101` @ `ab60ab5`（新增 worktree，PLANNED-FREEZE 模板按步骤 1 勘源码后自行冻结设计）
- 路由：`new-provider/glm-5.3-flash` max，零成本
- Worktree：`C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h12-101`（独立、干净）
- ASTRA 交互区：黑板无本任务 ASTRA-DEV 交付，自主开发。

## 实现

`Scripts/H12/KeyboardLab.cs` 纯 C#（无场景/设备依赖）：

1. **`KeyboardLab` 静态布局**：QWERTY A–Z 三行键位（10/9/7 键），18 mm 键距，行间半键距错位（真实键盘 stagger）；每键携带字符、平面网格中心（米）、行/列与**标准盲打指尖映射**（8 指枚举；R/T、F/G、H/J 等分界列归索引指；字母-only 布局右小指仅 P）。`TryGetKey` 大小写不敏感、`KeysForFinger` 反查、`PressTargetPositionMeters` 生成悬停高度下的按压目标点（非字母/NaN/负高度类型化拒绝）。
2. **`KeyboardTextBuffer`**：显式两段式按键流（Aim→Confirm）+ Backspace + Reset。无效字母、无 Aim 的 Confirm 计入 `RejectedPresses` 且缓冲不动；Aim 自动归一大写；确认/拒绝计数器独立留存作回执。

## 结果

- 定向 EditMode `Neuralife.VirtualHand.Tests.KeyboardLabTests` **10/10 PASS**，退出码 0（`evidence/GLM-H12-101/targeted.xml`）。
- 布局：恰 26 键无重合中心；行降序、半键距错位（A 较 Q 右移 0.5 pitch）；所有中心落在半键距网格上（float 边界双容差断言）。
- 映射：home 行 A/S/D/F/J/K/L 七指标准对应；8 指全在手且每指至少 1 键（字母-only 下右小指恰 1 键 = P）。
- 缓冲语义：Aim→Confirm 追加字母、无效键与空 Confirm 计拒绝、Backspace 空缓冲 no-op、Reset 清文本保留计数、小写归一。

## 迭代（诚实披露）

5 轮：CS0234（`System.Argument` 是 .NET 7+ 类型，Unity 2022.3 应为 `ArgumentException`；首次 python 替换模式未命中实际调用形态）→ 静态初始化 `IndexOutOfRangeException`（`FingerFor` 数组索引公式在 I/O/P 列越界——重写为逐行显式 switch，可读且无越界）→ 7/10（RightPinky 0 键、半键距网格断言未考虑 stagger、Backspace 测试自身逻辑写反）→ 8/10（I 键被 col==7 分支抢走、RightRing 1 键、float 网格边界）→ 终轮 10/10。实现侧真缺陷 1 处（索引越界），其余为测试侧错误。

## 局限

纯平面几何与文本语义验证（1 unit = 1 m 场景约定）；指尖映射为标准盲打模型，非实测手部数据；无碰撞体/渲染（headless batchmode 无 visual 证据，按规格 visual 项不适用）；`HomeFingers` 数组现仅作枚举载体。

## Commit

单一本地提交（`git log` 首行，含实现 + 测试 + 证据）。回滚：revert 该孤立提交。
