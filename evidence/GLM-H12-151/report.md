# GLM-H12-151 证据报告

## 交付

26 键虚拟键盘几何实验室，契约 `virtual-keyboard-geometry/v1`，隔离实现：

- `Assets/VirtualHand/Scripts/Runtime/Diagnostics/VirtualKeyboardGeometry.cs`
  — 纯类型化查表：三行错位布局（QWERTYUIOP/ASDFGHJKL/ZXCVBNM），
  x = 19000*c + offsetUM[r]（offset 0/4750/14250 μm），键 17000×17000 μm
  **半开矩形**（own left/bottom，exclude right/top）；|n| ≤ 6000 μm 板厚门控；
  **非有限输入在换算前拒绝**；米→μm 用 midpoint-away-from-zero 再做整数精确比较；
  世界入口经 InverseTransformPoint（u→X, v→Z, n→Y），lossyScale ≠ 1 直接拒绝
  （不支持缩放板，从不静默重缩放）。
- `Assets/VirtualHand/Scripts/Editor/VirtualKeyboardLabSceneBuilder.cs`
  — BuildScene（26 个可见键帽 + 标签，全部由冻结微米表推导；slab 视觉在
  子物体上，根 Transform 保持单位缩放承载契约变换）；SetProbe（手动探针，
  source-label + board-local μm 证据行；精确高亮 1 个候选或 0 个）；
  TryGetCandidate 类型化入口；MenuItem 入口可重建并保存场景。
- `Assets/VirtualHand/Scenes/Diagnostics/VirtualKeyboardLab.unity`
  — 已用 executeMethod 实际生成（201 KB，含键帽/标签/探针/相机/灯光）。
- `Assets/VirtualHand/Scripts/Editor/Tests/VirtualKeyboardGeometryTests.cs`

## 测试证据

- 命令：`Unity.exe -batchmode -nographics -runTests -testPlatform EditMode
  -testFilter Neuralife.VirtualHand.Editor.Tests.VirtualKeyboardGeometryTests`
- **9/9 通过，EXIT=0**（`evidence/GLM-H12-151/targeted-editmode.xml`，2026-12-01）
- 覆盖（独立冻结 fixture，不取自被测代码）：
  1. 全部 26 键中心 → 各自键身份（行列也验证）
  2. 每键四边：左/下 owned、右/上 excluded（半开）
  3. 键间隙、行间水平带、板外四侧 → None
  4. 板厚冻结 fixture：n=+6000/−6000 allowed；+6001/−6001 refused；6000.6μm（→6001）refused
  5. 非有限探针（NaN/±Inf，含 n 通道）→ 换算前拒绝
  6. midpoint-away-from-zero 冻结断言（0.5μm→1、−0.5μm→−1）
  7. 平移+旋转板（1.25/0.03/−0.7 + Y37.5°Z6°）：同一 local 探针分类一致（G 键）
  8. 缩放板拒绝（never silently rescaled）
  9. SceneBuilder 集成：G 键探针 → 恰好 1 个 emissive 高亮；板外探针 → 0 个；
     builder TryGetCandidate 与几何层一致

## 与 DS-H12-151 Codex 审查教训的对齐

复用兄弟任务（DeepSeek）两轮打回的教训：显式有符号 n 为必填参数
（无默认值可绕过）、17000 μm 键宽与 0/4750/14250 偏移逐字对齐 v1 规格、
midpoint-away-from-zero 换算、±6000/±6001 独立冻结边界。

## 诚实范围与偏差说明

1. **测试文件路径偏差**：spec PLANNED 路径为
   `Assets/VirtualHand/Tests/Editor/…`，但该目录由
   `Neuralife.VirtualHand.Tests` asmdef 治理且**不引用** Editor 程序集；
   改动现有 asmdef 违反 change_plan（modify 仅限新任务文件）。故测试落在
   已有 `Neuralife.VirtualHand.Editor.Tests` asmdef 治理的
   `Scripts/Editor/Tests/`（引用 Neuralife.VirtualHand.Editor）。类与断言
   全部保留，仅目录不同。
2. 中间迭代诚实保留：一次 CS1503（SetProbe 收到 GameObject）；
   一次场景保存的先有鸡问题（OpenScene 先于 SaveScene）——均单行修复；
   一次测试期望键位写错（home row 第 4 列是 G 不是 H）。
3. 首次运行借用同盘兄弟 worktree 的 Library 缓存副本（1.5G）加速导入；
   未修改任何共享资产。
4. 几何候选明确区别于 contact/HID/手指身份/已提交键（契约要求）；
   HID replay 与 contact 权威保持分离，无既有生产文件被修改。
5. 本轮单任务未跑广泛回归（兼容任务数 < 3）。

## 提交

单一本地 commit（见网关写回的 hash）；无 push、无 merge。

## rework 2 (v4 审查打回修复)

Codex 审查三点逐一修复（`VirtualKeyboardGeometry.cs`）：

1. **有限但不可表示的米值**：新增 `MaxRepresentableMetres = 9.2e12`
   （×1e6 后仍严格小于 long.MaxValue），`TryGetCandidate` 经
   `TryMetersToUM` 拒绝超界值——绝不静默回绕进键范围；
   `MetersToUM` 公共方法对超界/非有限抛 ArgumentOutOfRangeException。
2. **Math.Abs(long.MinValue) 抛异常**：板厚比较改为有符号双不等式
   `n < -6000 || n > 6000`——对 long.MinValue 安全。
3. **列号窄化前未验范围**：行与列的验证全部在 long 域完成
   （rowLong/colLong 与 3/键数比较），只在证明 < 上界后才窄化为 int；
   巨大有限 X 不再能截断别名到某个键上。

### 新增回归（审查指定）

- `Rework2_MaxFiniteInputs_RefusedNeverWrapped`：max finite（含
  double.MaxValue）逐通道拒绝；界内巨值按板外处理
- `Rework2_HugeFiniteX_DoesNotAliasAKey`：±1e9/1e12 m 不别名
- `Rework2_ExactMinimumNormal_ComparedSigned`：long.MinValue 级 |n| 不抛异常被拒绝；−6000μm 恰好仍允许
- `Rework2_MetersToUM_RangeGuards`：守卫方法直测（含 9.2e12 精确转换 = 9.2e18 μm）

### 测试证据（r2）

**13/13 通过，EXIT=0**（`evidence/GLM-H12-151/rework2-editmode.xml`）；
原 9 项回归（26 中心/半开四边/间隙/±6000±6001/旋转板/缩放拒绝/集成）全保留。

### 诚实范围说明（r2）

一次测试期望值自身写错（9.2e12 m 应为 9.2e18 μm，首跑失败后修正——
产品代码转换正确）。审查第 4 点（DS oracle differential/non-keyboard
validation）属 spec steps 4/后续集成节点，本轮不声称完成。
