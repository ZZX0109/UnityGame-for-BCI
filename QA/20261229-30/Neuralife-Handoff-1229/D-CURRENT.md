# 鹅湾收纳社 · D 交接 · 2026-12-29

## 当前车旁早餐 · E50 V2.1 · D05

[启动本轮游戏](../GooseD-Evidence/Start-E50-Breakfast.cmd) · [操作卡](../GooseLink/Tools/GooseCove/E50Breakfast.md) · [三单成败与中断时间线](../GooseD-Evidence/WeeklyD/README.md) · [逐单日志](../GooseD-Evidence/WeeklyD/weekly-audit/audit.html) · [交给 A 的增量说明](../GooseD-Evidence/WeeklyD/A-compare.md)

本地 GooseLink 的 feature/goose-station-1229 为 5fb7dae2，GitHub 为 02dc8841。本轮 3 个本地提交，未合并、未推送。DOCKED 后松开左键，按 B 单杯、K 推盒、L 双件。L 完成咖啡后空手按 P 暂停，再按 P 继续。Esc 中止后松手，空格重新驻车，等 DOCKED 后重开。

EditMode 29/29、PlayMode 143/143，54 单合成日志配对通过。三组故障阶段与连续 10 次重开已覆盖。独立计分的 32 个夹具结果符合预期，两段现有桌面仿真记录缺少主动释放和落稳，均为未知。保留鼠标操作，真实手和人工体验待验。仿真程序禁止连接实体控制。

## 上一版车旁包 · 02dc8841

[上一版启动](../GooseD-Evidence/Start-E50-Breakfast-V21.cmd) · [原操作卡](../GooseD-Evidence/E50-v21/E50Breakfast-02dc8841.md) · [历史验证](../GooseD-Evidence/E50-v21/README.md)。该版基于 E50 专项 317aa999，2026-12-29 16:03 已推送到 [GitHub 02dc8841](https://github.com/ZZX0109/UnityGame-for-BCI/commit/02dc8841895addb4a2cd080ae12b9115eb3fd0b3)，[推送后回读](../GooseD-Evidence/E50-v21/github-02dc8841-verified.txt)当时与本地一致。旧交付清单的启动脚本及操作卡校验值对应本段两个备份。历史 EditMode 29/29、PlayMode 131/131。

以下为独立版及此前 StationWin3 的交接快照。历史车旁包可用 [StationWin3 启动脚本](../GooseD-Evidence/Start-E50-Breakfast-StationWin3.cmd)，文件内容与原启动脚本相同。旧清单中原车旁启动脚本的校验值对应这一备份。

## 现在怎么玩

1. 双击 [独立版启动脚本](../GooseD-Evidence/Start-Breakfast.cmd)。先看到[第 02 关「推开蓝盒」](../GooseD-Evidence/Win8/Breakfast.png)，鼠标、右手标签、种子 74，订单为一杯拿铁。
2. 先点露出的杯口，应拒绝取杯。按住蓝盒往右拖到让开，松手。
3. 按住杯子约四分之一秒，抬起后把指针拖到托盘的圆垫中心再松手，落稳后计 1。放偏可重试。R 重开，N 换关，左下切到经典收纳。

[一页操作卡和反例](../GooseD/Tools/GooseCove/Breakfast.md) · [旧车旁版启动](../GooseD-Evidence/Start-E50-Breakfast-StationWin3.cmd) · [车旁初始相机](../GooseD-Evidence/StationEntrance/WheelchairIndoor.png) · [合成订单完成画面](../GooseD-Evidence/station5.png)。车旁版为独立的 E50 仿真联动，虚拟驻车松杆显示 DOCKED 后按 **B**，Esc 中止，重新驻车后可重试。独立版的 D 键只模拟许可。双击启动脚本时保留整个相邻构建目录。

## 构建和可回退范围

同一仓库 [ZZX0109/UnityGame-for-BCI](https://github.com/ZZX0109/UnityGame-for-BCI)，Unity 2022.3.62f3c1。[构建前远端核对](../GooseD-Evidence/final-remote.txt) · [构建 GUID、完整路径、局部改动与 SHA-256](../GooseD-Evidence/Delivery.json)。工作树在本文件上一级。

2026-12-29 11:01 已推送 [独立版 be76f500](https://github.com/ZZX0109/UnityGame-for-BCI/tree/feature/goose-breakfast-1229) 和 [车旁版 9f674c38](https://github.com/ZZX0109/UnityGame-for-BCI/tree/feature/goose-station-1229)，两分支远端与本地一致，未合并。车旁版沿用已测的 E50 基底 7c639b0f，未纳入 E50 原分支后续 6 个提交。[推送后核对](../GooseD-Evidence/github-1229-verified.txt)。本次只新建两个游戏远端分支，未修改 main、Opt 或 C 原分支。

| 用途 | 版本与来源 | 实际入口 |
|---|---|---|
| [GooseD](../GooseD) | feature/goose-breakfast-1229 @ be76f500f2a0160fd4d1a0df9f519053ab64c4f9。起点 codex/vr-goose-sorting @ 71da17f29f2a0d90ef6614ad9d1637a9a5cf5ef6 | Win8 / GooseCove.exe，e300f1b9174c4b918b4b81afd5aac810。[构建日志](../GooseD-Evidence/build8.log)。Assets/GooseCove/Generated/Breakfast.unity 与同目录 GooseClassic.unity。新建用 Tools → Goose Cove → Create Breakfast Scene，经典和自由手保留原 Create Playable Scene、Create Free Hand Sandbox |
| [GooseLink](../GooseLink) | feature/goose-station-1229 @ 9f674c38858ce149041b85e477ca3b5908e86db2。基于 C 本地 7c639b0f58b87c87c60f50fafc702cda1774ad71，含 4a546c67 驻车接口。构建时远端 feature/e50-sim-20261228 为 3d60510de42f127a434c796092aea009914dd78c，11:01 回读为 317aa9990f4dab7499db6002f538f2d6929a07fa | StationWin3 / GooseStation.exe，03cc2b9799ea4aaebc2813d7e936adc5。[构建日志](../GooseD-Evidence/stationWin3.log)。仅 Assets/Neuralife/Wheelchair/WheelchairIndoor.unity，参数 `-nlScene WheelchairIndoor --e50 --goose-station` |

- [独立改动文件](../GooseD-Evidence/Standalone-files.txt)。沿用 GooseRound、GooseCourse、GooseSession、GooseW02 和工作坊。8da543ad 增加按 epoch、票据、物件和手侧校验的取消入口，并明确 W02SphereGrip 的手侧类型。4c80aca6 新增原创模型、场景、中文界面、六关订单、抓放事实和驻车适配、合成案例及记录。a6ded5d4 独立修订离线汇总。be76f500 隔离模拟驻车按钮并补充操作卡。
- [联动改动文件](../GooseD-Evidence/Linked-files.txt)。25fdfe62 将相同早餐模块接到 C 的虚拟车桌和原相机，复用驾驶锁与终态接管。9f674c38 加入可选启动自检并同步按钮。两份 Breakfast 目录已比对一致。回退以各自基底和提交顺序为准，可在单独工作树检出前一提交。不要把两个分支整体合并。
- 两包均由本地工作树构建。Unity 自动写回 OpenXR Editor Settings、OpenXR Package Settings 和 ProjectSettings.asset，未纳入提交。[独立差异](../GooseD-Evidence/GooseD-settings.diff)与[联动差异](../GooseD-Evidence/GooseLink-settings.diff)已存。联动树另有自动生成的 R5Rehab12/Resources/Materials 及 .meta。两树保留各自包锁和 Library，未更改全局 XR 源配置。

## 对照结果

全部是开发期软件检查。下列联动和独立套件有重叠，不相加。脚本没有替用户完成首次正式操作。

| 检查 | 基线 | 本次结果 |
|---|---|---|
| Node 规则与共享向量 | [5/5](../GooseD-Evidence/baseline-node.txt) | [5/5](../GooseD-Evidence/final-node.txt)，0 失败 |
| Python 离线工具 | [20/20](../GooseD-Evidence/baseline-python.txt) | [36/36](../GooseD-Evidence/final-python2.txt)，含原 20 项，0 失败 |
| C# 规则和工作坊 | [35 步、128 种子、15 搬运、3787 托盘组合、1152 课程和时钟](../GooseD-Evidence/baseline-core.txt)，[32 场景和 12 变体](../GooseD-Evidence/baseline-workshop.txt)通过 | [原条件重跑通过](../GooseD-Evidence/final-desktop.txt)。新增驻车、972 条订单断言、108 条外部事实断言通过。用本机 .NET 10 引用包执行，未宣称原生 .NET 8 |
| Unity 独立 | 未修改基线在包解析、随后在 C# 编译处阻塞，没有原版通过数 | [W02 EditMode 2/2](../GooseD-Evidence/edit2.xml) · [经典适配阶段 PlayMode 14/14](../GooseD-Evidence/classicPlay.xml) · [最终 PlayMode 20/20](../GooseD-Evidence/play4.xml)，原 14 项和 6 项早餐，含连续重入 10 次 |
| Unity 联动 | [C 驻车用例 5/5](../GooseD-Evidence/stationBase.xml) | [14/14](../GooseD-Evidence/link5.xml)，C 5、共用早餐 6、联动 3。无失败或跳过 |
| Windows 成品 | 未运行原版成品 | [独立包首帧](../GooseD-Evidence/preview8.log)已核对。[联动包启动](../GooseD-Evidence/StationWin3--check-goose-entry.log)确认未授权、无活动订单。[场景检查](../GooseD-Evidence/StationWin3-nlSmoke.log)显示 WheelchairIndoor、相机 1、缺失组件 0。玩家从头到尾操作仍待手测 |

- [合成矩阵](../GooseD-Evidence/breakfast-matrix.csv)为 Clear、Side、Blocked × 左右手标签 × 73、74、75，共 18/18。种子 73 的[强取被拒](../GooseD-Evidence/breakfast-blocked.csv)在 1020 ms 计 0，[右推后成功](../GooseD-Evidence/breakfast-cleared.csv)在 1800 ms 确认 1 次，同一帧重送不加分。两条轨迹分属不同局。
- [独立合成实录汇总](../GooseD-Evidence/FinalTraces/play4.json)显示第 02 关启动 1、有效 1、完成 1，尝试 2、拦截 1、确认 1，总时长和扣暂停时长均为 1605 ms。[联动实录](../GooseD-Evidence/FinalTraces/link5.json)仅取 level 5、linked 行，启动 3、有效 1、完成 1，失焦和过期各无效 1，恢复 2，总时长和有效时长合计均为 1228 ms，均为合成时钟。无重复确认。[联动日志](../GooseD-Evidence/link5.log)的三条路径计数依次 1、0、0，相机保持，轴心保持 (1.47302, 0, 4.50130) 米，均无自动重新授权。局号对应同目录 JSONL 与 result.json。
- 真实手测记录保留在本机 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Game04-VirtualHand\GooseBreakfast`。空缺观测保持缺失，先留首次结果再重试。验收口径和逐关按键见操作卡。

## 中途问题和复现

| 首次位置 | 触发及处理 |
|---|---|
| [baseEdit.log 第 88 行](../GooseD-Evidence/baseEdit.log) | 干净副本首开运行 W02SphereGripTests，PICO OpenXR Git 下载 21.1 秒后连接失败。采用本机锁定版本 3aa3e62bff41df618529eeb60ff02c29a515dafe 的缓存副本 |
| [edit1.log 第 1734 行](../GooseD-Evidence/edit1.log) | 包解析成功后，同一筛选首先报 W02SphereGrip.cs 第 33 行 CS0019。指定 TrackedTasks.SeatedHandSide 后通过 |
| [build1.log 第 429 行](../GooseD-Evidence/build1.log)、[build2.log 第 354 行](../GooseD-Evidence/build2.log) | 批处理从未保存场景增量建图失败，继而无法激活目标。改用单场景生成、校验既有文件后重用。早期隐藏窗口[抓图](../GooseD-Evidence/preview3-first.png)为黑帧，现用显式渲染目标，预览不写正式成绩 |
| [stationWin1.log 第 2169、2178 行](../GooseD-Evidence/stationWin1.log) | 初版构建报告未具名场景的左右手脚本警告。最终成品活动场景自检为零缺件，未验证头显手部。旧桌面入口默认查找 PhysicalGraspLab，启动器现显式选择 WheelchairIndoor |
| [link3 原始对局](../GooseD-Evidence/FinalTraces/) | 失焦时 C 发出 interrupted，旧汇总将中断局归入有效未完成。已补充回归和分组，保留原始事件复算。游戏计分始终为 0 |

## 交给 A、B、C 的边界与下一步

- **A**　核对基点 Opt / optimization/hands-unified-1228 @ 23475eb1ac135fdee613e09b26c98c8a4952168a。其 4cc5ca09 已导入早期游戏和依赖，4316ccfd 使用 A 自己的 IStationStep。[四组引用编译](../GooseD-Evidence/OptCompile/20261229-105134-157/report.json)通过，范围仅编辑器、运行时、Windows 条件及 PlayMode 源码。[运行时代码差异](../GooseD-Evidence/Opt-23475eb1-to-standalone.diff)供逐项审阅，保留 A 的 BindStationPointer、StationPointer、握杆与许可顺序、额外结果字段和本地 GUID。移植中文 Canvas 时带上 UnityEngine.UI 引用，不要重复注册 D 的入口。下一项验证是同一整合包由菜单进早餐、返回日常任务再进，切换时不补分。未改动 A 的工作树。
- **B**　[同一布局输入](../GooseD-Evidence/Pairs/)提供 none、fixed、on-demand 各 21 个样本。仅给观察和操作，按序列逐帧消费。暂无 B 对此局的实际反馈。下一项是取得三份策略回传，比较首次分歧与 applied，保留原无辅助评测。
- **C**　[单独适配差异](../GooseD-Evidence/Station-only.diff) · [许可数据约定](../GooseD/Tools/GooseCove/Docking.md)。D 仅读驻车并交回结果，任务关闭后回中、重新握杆及授权仍由 C 判断。没有车旁许可不能开启联动订单。
- **还可编程**　先对接 A 的真实物件持有和手指支撑，再做多层遮挡、抽屉和双手开盖。鼠标自动抬升、Shift 模拟扶持，滑轨位移只说明代理交互。固定布局和位移门槛未覆盖真正的手掌绕行、质量和摩擦。缺少实测物性与标定时不推断力或真实可达性。
- **需设备和使用者**　Windows 环境报告 OpenXR runtime 不可用，未构建或安装含本次鹅湾的 PICO 包。后续先核对包内场景，再分手柄、裸手和左右侧做遮挡、失追、重入及帧时间验证。未连接实体设备，未进行人体或临床验收。
