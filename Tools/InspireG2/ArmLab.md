# 天工行者 DEX × RH5DG2 联动实验室

Windows x64 离线仿真，Unity 2022.3.62f3c1。手部沿用原实验室 13 个主动通道和 5 个联动关节。七个臂轴独立存储。桌面包的版本文件记录发布提交、程序提交与基线。程序内的 code 取构建时的源代码提交。

- [集成基线 c4f3304](https://github.com/ZZX0109/UnityGame-for-BCI/commit/c4f3304dbdac7e0c60042b5ab07e4df1e26b9309) · [本次程序源码 d02b7e6](https://github.com/ZZX0109/UnityGame-for-BCI/commit/d02b7e6a51c77e6c94ea3ef61aa4eef13ce6aa7e) · [变更文件](https://github.com/ZZX0109/UnityGame-for-BCI/compare/c4f3304dbdac7e0c60042b5ab07e4df1e26b9309...codex/rh5-arm-sim)
- [运行清单](EvidenceArm/verification.json) · [原始输入](arm-targets.csv) · [705 帧输出](EvidenceArm/arm705.csv) · [独立复算](EvidenceArm/arm-audit.json) · [录制包](EvidenceArm/recordings.zip)

## 三分钟操作

| 时间 | 操作 | 观察 |
|---|---|---|
| 0–30 秒 | 双击桌面交付目录的“启动机械臂联动.cmd”，也可直接打开 Windows/InspireG2Lab.exe，选择右上角“机械臂联动”。先用“整臂”，右键转视角，滚轮缩放 | 右上肩部为固定端，橙线是关节轴，蓝绿色圆片是初次放置参考点。切换“五指抓取”可用自由腕对照 |
| 30–60 秒 | 保持默认 44 mm 圆柱，点“复位并录制”，等待物体落稳后点“一键抓取”。降到指尖时切“近景”，抬升后切“腕侧”，结束时点“停止录制” | 五指负载连续满足后才离桌。经历三轴转腕、回正、落桌、松指、撤离。看右栏工件中心、中心升高和落点差。橙色触区表示受载，八区有效位表示通道可用性 |
| 60–90 秒 | 点“导出 CSV”，再点“原样回放”。暂停和单步后点“目标重算” | 回放重现记录，重算从新 Session 读取输入、校准和工况。两者均可切换视角 |
| 90–120 秒 | 重新进入联动，选“细腰”。观察五指闭合、搬运。途中点“中途接管”，进入“末端”后左拖平移，Shift 加左拖旋转，滑杆可精调 XYZ 和 Rx/Ry/Rz | 接管从当时反馈开始。抓取中心与手根是不同旋转枢轴。目标影强调期望，实体由实际臂角决定。可关闭目标影 |
| 120–150 秒 | 复位，进“臂轴”点“从实际角度进入逐轴模式”，微移 J1–J7。进“手指”点“接管手指”，调 13 路。恢复协同后可张开或合拢 | 手指独立时保留臂角。逐轴界面列出实际角与限位。按“抓取中心”或“手根位置”返回 IK |
| 150–180 秒 | 各自复位后在“故障”选择“锁止 J1”“全臂锁止”“超出臂展”“路径挡板”。零摩擦要从桌面开始，断档可在搬运途中触发 | J1 拒绝锁轴指令，全锁后目标改变但手根不跟随。红板阻挡时显示停步连杆。移除挡板后从反馈接管。失握会落桌，断档后需接管或复位 |

从末端页可修改截面宽度和初始偏航角，点击“应用复位”开始新试次。每次复位、切换工况或输入来源均结束现有录制。桌面程序启动参数 `-g2-arm` 直接进入联动。Unity 中继续使用 Neuralife → Inspire G2 → Open Lab，场景路径为 `Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity`。原场景已挂载 InspireLab，新增功能随该组件载入，无重复场景。

录制目录为 `%USERPROFILE%/AppData/LocalLow/DefaultCompany/Neuralife Inspire G2/InspireG2`。使用自带样例时，退出程序，将一个 v7 JSONL 放入此目录并使它成为按文件名倒序排列的第一项。启动后点“原样回放”或“重新计算”。CSV 以录制同名保存。需要完整位姿、校准、解算、冲量与错误信息时使用 JSONL。

## 实测裁决

| 项目 | 结果 | 核查依据 |
|---|---|---|
| 原有基线 | 17 项 EditMode、4 项 PlayMode 通过 | [编辑](EvidenceArm/ArmBaselineEdit.xml) · [场景](EvidenceArm/ArmBaselinePlay.xml) |
| FK 三组掌位姿 | 最大约 0.000068 mm 和 0.000017° | [EditMode](EvidenceArm/ArmEdit.xml) 的 FixedChain |
| 几何逆解 | 705/705，独立双精度复算最大 0.000891 mm、0.000198°，无非有限值或越限 | [独立审查](EvidenceArm/arm-audit.json) |
| 40 Hz 逐点关节限速 | 峰值约 0.775 rad/s、2.043 rad/s²，位置 P95 约 0.00041 mm，峰值 0.00089 mm。目标本身变化慢，未触发速率上限 | [每帧关节和残差](EvidenceArm/arm705.csv) |
| 40 Hz 用户端平滑 | 位置 P95 3.164 mm，峰值 3.461 mm。姿态 P95 1.313°，峰值 1.424°。中心沿参考切向拟合滞后约 41.25 ms | 这是目标跟踪滞后，未测设备端延迟 |
| 44 mm 圆柱 | 三次重新初始化均完成，各 677 帧，其中五指悬空承载 394 帧。物体升高 82.22 mm，水平净移 96.38 mm，最终三维落点误差 1.02 mm，峰值接触穿入约 1.18 mm。末 20 帧物体受桌面支撑且已无手部接触 | [一次](EvidenceArm/arm-success0.csv) · [二次](EvidenceArm/arm-success1.csv) · [三次](EvidenceArm/arm-success2.csv) |
| 固定 44 mm、0° 偏航 | 圆柱、椭圆柱、圆角方柱、细腰轴、八棱柱 5/5 完成 | [圆柱](EvidenceArm/arm-zero0.csv) · [椭圆](EvidenceArm/arm-zero1.csv) · [方柱](EvidenceArm/arm-zero2.csv) · [细腰](EvidenceArm/arm-zero3.csv) · [八棱](EvidenceArm/arm-zero4.csv) |
| 反例 | 全臂锁止，目标变化 65 mm，七轴未移动。超范围拒绝，J5 挡板、桌面、孔框均能停步。零摩擦仅升高 0.03 mm，断档 300 ms 后物体落桌 | [锁轴与中断记录](EvidenceArm/recordings.zip) |
| 重算 | 在内存清空逐帧 target、feedback、solid 后从 v7 输入重建，默认成功试次物体中心最大差值 0 m | [PlayMode](EvidenceArm/ArmPlay.xml) 的 ReplayWithoutAnswers |

三次同条件试次验证确定性，不能外推为随机扰动成功率。独立复算对所有本轮记录从实际关节角重建右掌，最大位置差小于 0.00020 mm。仿真数值一致性不代表实体装配精度。

### 自动化测试范围

- 正式 [EditMode](EvidenceArm/ArmEdit.xml) 145 项，144 通过、0 失败，ReplayRecordedHandContact 缺少外部手部记录跳过。另用 [240 帧合成输入](EvidenceArm/shared.json) [单独复测通过](EvidenceArm/ArmShared.xml)。无真机数据。
- [PlayMode](EvidenceArm/ArmPlay.xml) 18/18 通过。包含原有测试、独立逐轴与逐指、非零台架变换、暂停与单步、三轮抓放、五种形状、重算与故障。Matched 对照测试要求记录全部工况、保持自由腕能力并验证联动成功和失败原因。其通过不代表联动五组大角度全部成功。
- Python 回归 [12](EvidenceArm/strict-tests.txt) + [20](EvidenceArm/motion-tests.txt) + [32](EvidenceArm/dexterity-tests.txt) + [33](EvidenceArm/sequence-tests.txt) + [14](EvidenceArm/adaptive-tests.txt) 共 111 项通过。[旧记录](EvidenceArm/legacy-verify.json)覆盖 v2–v6。v1 保留兼容入口，本轮没有独立 v1 样例。未跑其他游戏全仓回归。
- Windows x64 构建成功，以 1280×720 自动走查 57 张画面，含 8 张机械臂画面。自动化使用实际场景控制方法，未逐按钮做操作系统层面的鼠标点击验收。后台图像来自 Unity 相机，无 HUD。桌面版运行时可见操作面板。
- 早期复测发现暂停恢复用例只等待两个渲染帧，时间可能短于一个仿真步。现改为在 1 秒内检查仿真时钟是否前进。固定台架孔框试验改为让法兰在框体高度穿过。ArmBaseline 文件对应初始代码，ArmEdit、ArmPlay、ArmShared 对应正式程序。Git 中的 XML 隐去本地路径，桌面 Raw 目录保留原件。

### 第六轮五组原姿态对照

每列两项依次为自由腕、机械臂。位置误差按末帧到目标的三维距离，失败试次未放稳时仅作位置差。未启动记作零承载。无掉落仅表示测试窗口中未出现搬运途中意外触桌，不能视作已放稳。

| 工件与初始角 | 结果 | 空中五指帧 | 穿入 mm | 末帧位置差 mm | 臂侧停步 |
|---|---|---|---|---|---|
| 圆柱 34 mm −36° | 成功 / 成功 | 392 / 392 | 1.167 / 1.167 | 0.56 / 0.70 | 无 |
| 椭圆柱 48 mm +61° | 成功 / 失败 | 391 / 0 | 1.185 / 0 | 0.46 / 96.01 | 起点未求得限位内解 |
| 圆角方柱 39 mm −57° | 成功 / 失败 | 394 / 234 | 1.273 / 1.186 | 0.08 / 82.23 | 完成抬升和横移，转腕时无有效解 |
| 细腰 42 mm +37° | 成功 / 失败 | 394 / 0 | 1.177 / <0.001 | 0.75 / 96.01 | 上方对齐无有效解 |
| 八棱柱 49 mm +71° | 成功 / 失败 | 394 / 0 | 1.311 / <0.001 | 0.07 / 96.03 | 起点未求得限位内解 |

[初次对照](EvidenceArm/first.csv)中联动 0/5。检查短腕连接、改进初始冗余姿态搜索后，[最终对照](EvidenceArm/arm-matched.csv)自由腕全程可达 5/5，联动起点可达 3/5、全程 1/5。保留四项失败和初次试验数据。局部数值求解失败不能证明所有关节姿态都无解。下一步优先做全路径冗余姿态规划和受约束的备用进给方向。不得通过移动基座、跳过转腕或绑定物体提高成绩。

## 物理与数据边界

- 模型来自 [天工行者 DEX 整机](https://github.com/luckylhf/Tienkung_Dex_Model_All/blob/01adf773a116709357e265b987664b4a0349bedd/urdf/tiangong3_inspire.urdf)及[独立右手](https://github.com/luckylhf/Tienkung_Dex_Model_All/blob/01adf773a116709357e265b987664b4a0349bedd/Inspire_RH5DG2/RH5DG2_R/urdf/RH5DG2_R.urdf)。[导入工具](fetch_arm.py)锁定两个 URDF 与七个 STL 摘要。网格只在本地构建，Git 提交配置和导入工具。源许可及厂商权利见 [Sources](Sources.md)，公开再分发网格或含网格的程序前需确认。缺少网格时以简化代理显示。
- 腰基座固定于 (−0.48, 0.35, 0.28) m，旋转单位阵，右臂根到第七轴按 URDF 原点和轴连乘。示意支架只供定位。安装矩阵由 F→H、H→P 和 S→P 逆变换连乘，合成位移 (0, 0, −0.0365) m，旋转 Rz(π/2)Rx(π)。Z 向上，米、弧度、四元数 xyzw，显示统一用 FK.World。挂接参数见 ArmModel.json。
- 末端先由目标中心减旋转后的截面偏心求手根，亦可直接输入手根。逆安装求法兰。世界角误差取最短弧旋转向量，权重 0.13 m，阻尼 0.003，最多 48 次迭代。前一实际角热启动，冷启动另做冗余姿态筛选。臂端软件限速取 URDF 与 2.8 rad/s 较小值，常规加速度上限 32 rad/s²，碰撞和失效停步立即清零。未模拟电机扭矩闭环。
- 手根、指腹碰撞和渲染共用执行限速及碰撞检查后的七轴 FK。关节扫掠按总角步长 ≤0.004 rad 细分。连杆胶囊采样间隔 ≤9 mm，半径外加 4.5 mm。相邻件共享关节，J5 与 J7 只排除靠腕连接两端各 20 mm，法兰与手连接处不互检。桌面、孔框、挡板、非邻接臂段和手部样点按代理判定。腕臂碰撞属于近似检测，工件仍使用原三角网格与约 1 ms 物理子步、法向和摩擦冲量、重力。允许指腹负载，未对整个手臂做逐三角形柔性接触。
- 录制 v7 单独保存 7 轴目标、实际角和速度、13 路手命令与反馈、安装矩阵、基座、模型摘要、误差、停止原因、八区有效性和工件位姿。CSV 为精简数据，JSONL 为原始依据。历史 v1–v6 保留读取逻辑。失联期间保持臂角并推进无驱动工件物理，必须从反馈接管。暂停则停止仿真步进。
- Windows 离线构建排除独立程序的 XR 自动初始化。未连接或验证 PICO、实体机械臂、实物法兰、力传感器、通信时延和实体安全功能。真实设备前需重新校准关节方向、零位、安装变换、扭矩、碰撞外形、载荷与通信中断保护。

## 复验

在 Unity 工程根目录使用下列命令。两项模型恢复只在本地首次缺网格时需要联网。如已缓存整机和独立手 URDF，可在本地调用 check_arm.py 直接指定整机文件。离线 Python 复算采用 Python 3.12、NumPy 2.2.6、SciPy 1.15.3。

```powershell
python Tools/InspireG2/fetch_model.py
python Tools/InspireG2/fetch_arm.py
$env:G2_SHA=git rev-parse HEAD
# 运行 README 中的 EditMode 与 PlayMode 两个程序集命令，或在 Unity Test Runner 运行
python -B Tools/InspireG2/check_arm.py Library/Tienkung/tiangong3_inspire.urdf Results/InspireG2
python -B Tools/InspireG2/verify_record.py Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json Results/InspireG2/arm-success0.jsonl
```

通过 Neuralife → Inspire G2 → Build Windows 构建，或在已有 [批处理命令](README.md)使用 Neuralife.G2.Editor.Build.Windows。使用 `-g2-capture <空目录> -arm-only` 在可用图形环境跑八张联动截图。隐藏窗口缺少交换链画面时直接渲染真实场景相机，离屏图不含操作面板。

[整臂](EvidenceArm/arm_full.png) · [接触](EvidenceArm/arm_close.png) · [搬运](EvidenceArm/arm_carry.png) · [转腕](EvidenceArm/arm_turn.png) · [放稳](EvidenceArm/arm_place.png) · [细腰](EvidenceArm/arm_waist.png) · [锁止](EvidenceArm/arm_lock.png) · [挡板](EvidenceArm/arm_plate.png)
