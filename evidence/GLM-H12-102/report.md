# GLM-H12-102 — 十指输入覆盖、同手/双手连续按压、多指冲突处理（LONG-TERM-V112-102）

- 任务：`GLM-H12-102`（H12 / P0，owner: glm）；基线 `agent/glm-h12-102` @ `ab60ab5`（新增 worktree；实现依赖 H12-101 的 KeyboardLab 类型，同基线链顺序复制引入）
- 路由：`new-provider/glm-5.3-flash` max，零成本
- Worktree：`C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h12-102`（独立、干净）
- ASTRA 交互区：黑板无本任务 ASTRA-DEV 交付，自主开发。

## 实现

`Scripts/H12/TenFingerInputArbiter.cs`——H12-101 Keyboard Lab 之上的十指仲裁器（纯 C#）：

1. **十指覆盖**：`Press(finger, key)` 对 8 个布局指枚举（字母-only 键盘）+ 未定义枚举类型化拒绝（`FingerNotPartOfLayout`/`UnknownKey`）； granted press 记录指/键/请求序号。
2. **同手/双手连续按压**：Press→Release→Press 重新授予（`Release` 返回被释放键；无持键的 Release 是类型化 no-op `ReleaseWithoutHold`）；`ReleaseAll` 帧末批量放手后新手势全新授权。
3. **多指冲突处理**（冻结规则）：一指恰持一键（`FingerAlreadyHolding`）、一键恰被一指持（`KeyHeldByOtherFinger`）——被拒请求类型化、计数、**零状态扰动**。
4. **显式分母回执**：`GrantedCount + RefusedCount = 总请求数`，无静默丢弃。
5. `TypeGrantedPresses` 桥接 `KeyboardTextBuffer`（每 granted press = Aim+Confirm 一步）。

## 结果

- 定向 EditMode `Neuralife.VirtualHand.Tests.TenFingerInputArbiterTests` **10/10 PASS**，退出码 0（`evidence/GLM-H12-102/targeted.xml`）。
- 覆盖：8 指同持 8 键；同指 press→release→press 重授予；同指双按拒、异指争键拒（均零状态扰动）；未定义枚举/未知键/空释放类型化拒绝；双手和弦按请求序产出 "HI"；ReleaseAll 后全新和弦；确定性双实例对照。

## 迭代（诚实披露）

2 轮：CS0246（KeyboardLab/KeyboardTextBuffer 在兄弟 worktree 未复制——同基线链顺序复制 KeyboardLab.cs+.meta 后解决）→ 终轮 10/10，首轮实现即通过全部行为断言（前次教训生效：枚举范围门、显式分母、测试侧状态清理一次到位）。

## 局限

纯仲裁语义验证：无物理按压时序（hold 时长/帧边界留给消费端）、无真实手指跟踪数据；`PressIndex` 已记录但测试仅断言授予序；冲突规则为冻结的"后到拒"（非"后到胜"），若产品语义不同需 Codex 裁定。

## Commit

单一本地提交（`git log` 首行，含 KeyboardLab.cs 顺序副本 + 仲裁器 + 测试 + 证据）。回滚：revert 该孤立提交。
