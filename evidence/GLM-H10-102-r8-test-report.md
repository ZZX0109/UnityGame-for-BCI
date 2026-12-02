# GLM-H10-102 r8 — 默认入口基线见证 + 采样重合零行程（v3 spec）

## 本轮范围（REWORK r8，v3 spec steps）

r7 的显式种子与 swing/twist 修复全部保留；本轮闭合"缺省入口"的语义：

1. **缺初始姿态时以首个合法测量建立基线**（`BeginRotate` 无种子调用）：
   - 新 `HasBaseline` 状态位：无种子时 BEGIN 不再隐式以 identity 作为
     首个绝对样本（旧语义让静止的非中立物体从自身初始姿态凭空记入
     首段行程）；
   - 首个**合法**样本成为基线：该帧净角与行程**均为 0**
     （`rotate_baseline` 账本行），基线帧本身永不产生位移；
   - 因果门继续适用：早于/等于 acquire 时间的样本仍被拒绝，基线不被
     无效帧建立（`HasBaseline` 保持 false，无污染）。
2. **采样重合零行程**：canonical 前后样本共线（|dot|≥1−1e−6）时 delta
   恒等——q·inverse(q) 的浮点舍入不再漏进账本（静止物体精确 0）。
3. **既有合成旧入口测试保留**：严格来源与谱系门不变；需要基线的旧
   测试在样本序列前插入 identity 见证帧（语义与 v3 spec 一致）。

## 测试（30/30 EditMode exit 0）

原 27 项全过（其中 8 项按 v3 语义插入见证帧），新增 3 项 R8 测试：

| 测试 | 验证 |
| --- | --- |
| R8_DefaultEntry_Static45Cylinder_TwoFrames_NoTravel | 默认入口 + 静止 45° 圆柱两帧 ⇒ 净 0 行程 0 |
| R8_InvalidFirstSample_Refuses_BaselineUntouched | 无效首样本抛出后基线仍未建立，后续合法样本正常测量 |
| R8_SeededEntry_Real90Delta_StillMeasured | 有种子路径：真实 90° 相对旋转仍精确测得 |

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Tests.GLMH10102Tests
  -testResults evidence/targeted-r8.xml -logFile evidence/targeted-r8.log
```

- 退出码 0；30/30 passed / 0 failed
- targeted-r8.xml SHA-256：
  `e6037f6406b2505fcabda128b5f73a7118738e90d6da80d87bc9e7c38c5cdb8a`
- 日志已脱敏（residual Ait: 0）

## 边界

- 独立观测路径无物体控制副作用（本轮未触碰任何驱动物体代码）
- 外部 Stage 2 四流轨迹验证仍按 v3 spec 属后续独立验收
- 全部合成/回放软件仿真；无参与者、无临床结论、无真机输出
