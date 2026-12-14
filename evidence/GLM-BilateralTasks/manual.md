# 双手 ADL 五任务套件 — 操作说明与验证结果

工作令：2026-12-11 双手动作开发（PhysicalGraspLab.unity）；r2 增强于 2026-12-14；
r3 完成于 2026-12-14。
范围声明：软件模拟与编辑器实测。PICO 真机（手部追踪/控制器）**未验证**，
下方逐项标注。无患者测量、无疗效声明；成绩完全由实际操作决定。

## r3 增强（2026-12-14）

- **套笔帽**：套好后帽**胶连在笔尖上作为一体**——松开双手后另一只手能拿走
  整支带帽的笔（实测 CapPen_SeatedCap_RidesPenAsOneUnit：携笔移动后帽
  跟随且保持 seated）；手直接抓帽拉拔仍可退出重试。
- **倒牛奶**：杯内新增**奶面可视化**（子节点，随液量缩放/升高）与
  **目标刻度环**（目标液位 0.25 L 处的浅黄环，玩家可目视判断停壶时机）；
  实测 PourMilk_MilkVisualTracksFillLevel：液面跟踪液量分数、reset 清空。
- EditMode **21/21** 绿（19 + 2 新增），见 results-r3.json。

## r2 增强（2026-12-14）

- **倒牛奶**：命中盒换成**实时落点几何**——奶柱从壶嘴垂直落下，落点取壶嘴
  在杯口平面上的投影；投影落在杯口半径内才接到，其余按偏离毫米数提示并
  停流。移开杯液面即时冻结，重新对准后续倒（实测
  PourMilk_CupMovedAway_LevelStopsThenResumes）。杯满后继续倒计洒出。
- **切土豆**：新增**砧板**道具，左手抓板边可把土豆+板作为一个单元重新定位
  （CutPotato_SteadyingHandCarriesBoardAndPotato）；**切位决定厚度**——刀相对
  土豆实时中心的横向偏移映射到 6–24 mm，每切一刀土豆体收窄，下一刀切位
  独立决定新片厚度。
- **端托盘**：托盘倾角改由**双手高度差驱动**（span 0.24 m，右高右倾）；
  单手托时向自由端倾 12°，另一手可重新抓握扶平（实测
  CarryTray_SingleHandTips_SecondGripResteadies）；双持时托盘跟双手**中点**走。
- 已合并并行掌内修复分支 `agent/inhand-fix-20261211`（Stage2 实时操作员层
  +骰子/笔训练体）；场景取对方重建版后重跑 BilateralSceneWiring 恢复菜单，
  并把 driver 缺失的 practiceTable 回退绑定到 Builder 的 StaticTable。
- EditMode **19/19** 绿（15 原有 + 4 新增），见 results-r2.json。

## 场景入口

1. 打开 `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity`。
2. 运行后点场景内菜单窗口 **"Bilateral ADL suite (manual desk)"** 里的
   **Start manual desk**（复用已验收的 ManualGraspDesk 双臂实验桌）。
3. 菜单顶部五个按钮切换任务（PourMilk / CutPotato / UnscrewLid /
   CapPen / CarryTray），切换即重置当前任务道具；**Reset task** 重置当前，
   **Stop manual desk** 退出回 preset 模式。
4. 双手输入：Inspector 绑 `leftHandTarget` / `rightHandTarget`
   （编辑器测试用 Bilateral Hand Targets 下的 Left/Right Transform；
   PICO 路由则把手部目标 Transform 与握持 bool 分别接控制器/手部追踪）。
   `leftGrip` / `rightGrip` 上升沿抓取、下降沿释放——玩家可随时停手、
   调整、重试。

## 五项操作说明

### ① 左手拿杯，右手倒牛奶（PourMilk）
- 左手抓杯（手到杯 3 cm 吸附域内按 grip），右手抓奶壶。
- 壶倾斜 **超过 55°** 且壶嘴位于杯口上方重叠区内才出液（0.22 L/s）。
- 倒到一半把杯移开 → 液面停止上升（PourPausedMidway 标记），
  重新对准杯口可继续倒；杯满（0.5 L）后继续倒计为洒出。
- **易误判**：倾斜不足 55° 外观像倒奶但不出液（实测用例
  PourMilk_BelowTiltThreshold_StaysDry）。
- 验证：✅ 编辑器 3/3 用例绿 ｜ ⬜ PICO 真机未测。

### ② 左手扶土豆，右手切片（CutPotato）
- 左手扶土豆（可选，仅固定位置），右手持刀从上方拉穿。
- 一次有效切只产一片：刀须从上方进入、穿过并离开土豆；停在土豆内
  或刀背触碰不重复计片；离开后刀自动重新武装。
- 连续切 3 片，厚度由横向步进换算并 clamp 在 0.006–0.024 m，
  三片厚度不完全相同（实测 Distinct ≥ 2）。
- **易误判**：刀停在土豆里静置任意帧数不会刷片
  （CutPotato_BladeRestingInside_DoesNotRepeat）。
- 验证：✅ 编辑器 3/3 ｜ ⬜ PICO 真机未测。

### ③ 左手扶罐，右手拧盖（UnscrewLid）
- 左手抓罐身、右手抓盖，右手绕轴转动累计角度（3 整圈 = 开盖）。
- 松手可换抓握姿势、可反向拧回（累计值为带符号数）；
  双手同转整个罐体时相对角度不变、进度不涨
  （UnscrewLid_CarryingBothHandsTogether_NoProgress 实测）。
- 满 3 圈后抬盖离罐口 >4 cm 即 LidLiftedOff 完成。
- **易误判**：只转 0.5 圈就抬盖不开（进度不足）。
- 验证：✅ 编辑器 3/3 ｜ ⬜ PICO 真机未测。

### ④ 左手持帽，右手握笔套帽（CapPen）
- 左手抓笔帽、右手抓笔；笔尖与帽口轴线对齐（dot > 0.92）且
  距离 < 0.05 m 时插入深度按接近量累积，满 0.024 m 套好（CapSeated）。
- 对歪时碰沿不累积（CapPen_SkewApproach_DoesNotInsert）；插半可拔出
  （深度衰减）、可重试；套好松一手后另一手可整支拿走。
- **易误判**：距离近但轴不对齐 —— 深度始终为 0。
- 验证：✅ 编辑器 3/3 ｜ ⬜ PICO 真机未测。

### ⑤ 双手端托盘送杯（CarryTray）
- 双手（或单手）托托盘两侧，托盘上放一杯。
- 倾角超过 25° 判定溢洒：杯沿倾斜方向滑动（TrayTiltedSpill）；
  杯脱出托盘下坠判定 TrayDropped。
- 平稳送达目标区（杯心水平距 ≤ 0.09 m）即 TrayDelivered。
- **易误判**：30° 的"小倾斜"在视觉上不易察觉但必判溢洒
  （CarryTray_TiltedTray_SpillsAndSlides 实测）。
- 验证：✅ 编辑器 3/3 ｜ ⬜ PICO 真机未测。

## 残留约束与跨任务计分检查

每任务第三用例强制走 **中途松手 → Reset → SelectTask 切换** 路径，
断言：
- 所有道具 `Held == false`（无残留抓握授权）；
- 非活动任务道具 `activeInHierarchy == false`（无残留碰撞体）;
- 新任务计分变量全部为初始值（无跨任务计分泄漏）。
15/15 全绿（见 evidence/GLM-BilateralTasks/results-r1.json）。

## 验证结果汇总

| 项 | 正常完成 | 易误判失败 | 中途松手→重置→切换 |
|---|---|---|---|
| 倒牛奶 | ✅ | ✅ 倾斜不足不出液 | ✅ |
| 切土豆 | ✅ | ✅ 刀内静置不重复 | ✅ |
| 拧盖 | ✅ | ✅ 整体同转零进度 | ✅ |
| 套笔帽 | ✅ | ✅ 对歪不插入 | ✅ |
| 端托盘 | ✅ | ✅ 30° 必溢洒 | ✅ |

- Unity 2022.3.62f3c1 batchmode，EditMode 15/15 绿
  （`evidence/GLM-BilateralTasks/results-r1.json`、`test-results-r1.xml`）。
- **PICO 真机：未测**。场景菜单、道具与判分逻辑均为软件层，
  真机部署尚需把手部目标/握持输入接到 PICO 追踪路由后重跑三件套。

## 已知边界

- 道具为 Unity 原语近似体（圆柱/球/立方体），非美术资产；
  倒奶流速、切片厚度、插入深度均为任务级标定常数（代码常量可调）。
- EditMode 下 `Collider.bounds` 不刷新，套件用构建时记录的包围盒
  现算（`PropBounds`），Play 模式仍走物理包围盒。
- 复用 ManualGraspDesk 桌面几何，不改动已验收的
  PhysicalGraspLabDriver / ManualGraspDesk / PhysicalGraspExecutor。
