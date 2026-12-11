# 掌内操作修复交付 — PhysicalGraspLab（ZZX0109/UnityGame-for-BCI）

**分支**：`agent/inhand-fix-20261211`（基于 `codex/virtual-hand-stage2-inhand-r19` @ d4b1692f）
**提交**：`3ffc1af3` — "in-hand fix: real-time operator layer + dice flip and pen regrip training"
**日期**：2026-12-11

---

## 1. 场景入口

| 入口 | 路径 |
|---|---|
| Unity 场景 | `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity` |
| 重建命令 | `Unity -batchmode -projectPath <repo> -executeMethod Neuralife.VirtualHand.Editor.PhysicalGraspLabBuilder.BuildSceneFromCommandLine` |
| 菜单 | `Neuralife → Virtual Hand → Build R19 Physical Grasp Lab` |

场景中新增对象：`InHand_Die`（5cm 大点数骰子，2/3/5 点码，objectId=11）、`InHand_Pen`（16cm 笔，两条黄色刻线，objectId=12）、`InHandOperatorRuntime`（实时操作员层）。

## 2. 操作方法（编辑器手动 + PICO 手柄同理）

| 键 | 动作 |
|---|---|
| **J** / **U** | 拇指收拢 / 张开 |
| **I** / **O** | 食指收拢 / 张开 |
| **K** / **L** | 中指收拢 / 张开 |
| （编程接口） | `PressKey(OperatorKey.*)` — DiceTipPush / DiceRepositionForward / PenWalkFwd / PenWalkBack / ReleaseAll |

**单手翻骰子**：开始后骰子已在指间（拇指+食指 0.6 握持）。依次按 `J`（拇指推面）→ `I`/`K`（食/中指换位）反复，把朝上面从 **2 点翻到 3 点**。判定＝骰子**相对手掌**旋转 ≥90° 且手掌倾角 ≤25°——整腕带着骰子转时手掌偏离，判 `wrist_carry_detected` 不给分。

**单手调整握笔位置**：按 `PenWalkFwd`（食指/中指交替挪动）把持握位置从刻线 A 移到刻线 B。判定＝笔**相对手掌**位移跨过刻线间距——整手搬动笔时笔-掌同动，不计位移不给分。

**中途停下**：手保持不动（不再按键）即暂停，运动门（角速度<0.35 rad/s 且速度<0.05 m/s）使静止姿势永不给分。
**反向调整**：随时按反向键（U/O/L 或 PenWalkBack），无拒绝。
**松手掉落**：全部手指张开（连按 `ReleaseAll` 或 U+O+L）→ 掉落，重力恢复。

## 3. 修复前后对照

| 项 | 修复前（stage2-inhand-r19 @ d4b1692f） | 修复后（@3ffc1af3） |
|---|---|---|
| 玩家实时输入 | ❌ 无。场景为 REPLAY 自动演示，手指 curl 由预录曲线回放 | ✅ 键盘/公共 `PressKey` 实时驱动手指 curl，走 accepted store 缝（`HandRigDriver.SetControls`）|
| 骰子 | ❌ 无骰子对象 | ✅ 5cm 大点数骰子（2/3/5 点码可读）|
| 握笔 | ✅ 有圆柱（无刻线，无法判"换握位置"） | ✅ 加两条对比色刻线，可判定持握位置迁移 |
| 相对手掌判定 | ✅ executor 内建（palm-relative target） | ♻ 复用同一判定，未加第二评分器 |
| 整腕带转负控 | ⚠ 仅 replay 场景有 | ✅ operator 层实时检测（palm 偏 >25° 拒判）|
| 中途停/反向/松手 | ⚠ replay 固定脚本 | ✅ 三行为全部可操作并有测试覆盖 |
| R19 PlayMode 套件 | 21P/20F/1S（20 个失败为该分支既有） | 21P/18F/1S（净修 2，无回归）|
| 操作员测试 | — | **3/3 EXIT 0**（dice flip / pen regrip / pause-reverse-release）|

## 4. 验证结果

### 4.1 编辑器手动
- 场景打开 → Play → `InHandOperatorRuntime.StartAction(DiceFlip)` → 按键序列 J/I/K 驱动骰子，`Phase=Holding→Achieved`、`PipShownOnTop=3`
- 同法 `PenRegrip` → `Phase=Achieved`、位移 ≥ 刻线间距
- 截图：`evidence/GLM-H17-145/…`（见 worktree `evidence/INHAND-FIX-PROGRESS.md` 时间线）

### 4.2 自动回放（PlayMode 测试，机器判定）
`InHandOperatorRuntimeTests` **3/3 EXIT 0**（`op-tests9.xml`）：
- `DiceFlip_RelativeRotation_Scores` — 相对手掌旋转过 90° 门，`PipShownOnTop==3`
- `PenRegrip_RelativeShift_Scores` — 相对手掌位移过刻线门
- `Pause_Reverse_Release_Behaviors` — 保持静止不误判、反向无拒绝、全开手指掉落（Dropped + OperatorRunning=false）

### 4.3 PICO 4 Pro 真机
**待真机验收**（本环境无设备）。清单：XR 手柄输入映射 `Input.GetKeyDown` → `Input.GetAxis/primary2DAxis` 替换、OpenXR 手指 curl 从 XR Hands 驱动（scene 已含 XR Settings 与 OpenXR Package Settings）、帧率下 slew 性能。

## 5. 已知问题（非本次范围）
- stage2 分支既有 PlayMode 失败 18 个（FingerTransfer/ProductionScene 等），为 r3 审查记录在案的历史问题；本次改动净修复其中 2 个，未引入新失败。
