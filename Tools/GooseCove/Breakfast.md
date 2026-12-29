# 鹅湾收纳社 · 早餐配单

## 三步开局

1. Windows 运行完整交付目录的 GooseCove.exe。Unity 2022.3.62f3c1 可打开 `Assets/GooseCove/Generated/Breakfast.unity` 后按 Play。新建场景用 **Tools → Goose Cove → Create Breakfast Scene**。
2. 默认是第 02 关、右手标签、鼠标练习、固定种子 74。按住蓝盒向右拖，留出取杯空间。先点被挡住的杯口，应该看到拒绝提示。
3. 按住咖啡杯约四分之一秒，看到离桌后把**指针**拖到托盘内的绿色圆垫中心，松开左键。等杯底落稳才记 1 件。落在外面自动回原位，可再次尝试。

## 手动操作卡

| 入口 | 动作及预期 | 再试一次 |
|---|---|---|
| 00 熟悉手势 | 在右下切换手侧，松开鼠标移近杯子，再按住并放回原地 | 到杯上立刻按下，尚未准备好应提示先放开 |
| 01 单杯订单 | 拖咖啡杯到圆垫 | 先试果酱、快速点放、离开目标区松手，都应为 0 |
| 02 推开蓝盒 | 先右推，后取杯 | 推一点就取杯仍会被拦截，继续推即可 |
| 03 双件配单 | 按订单顺序放咖啡和吐司，使用圆垫与方垫 | 先放吐司、放错垫、重复交杯均不加分 |
| 04 双手配合 | 按住 Shift 代表扶盘，另一侧按鼠标搬杯。放稳后再松 Shift。点交换双手再练一次 | 提前松 Shift 取消本次取放 |
| 05 到店取餐 | 独立版按 D 或点「模拟驻车」，获许可再取杯 | 持杯时再按 D、暂停、开设置或失焦均中止。按 R 重开 |
| 经典收纳 | 左下切到经典场景，点同类三只消除，H 提示，U 撤回，R 重开 | 七格满时按原规则处理。左上 Breakfast 返回 |

- 顶部箭头或 N 换关，R 重开，空格暂停和继续，H 恢复图文提示。设置可分别开关图示、文字、音效，更换种子 73、74、75 或切换允许的布局。改布局、种子、手侧会开启新局。当前持有中断需重新取物。
- 鼠标手侧是练习标签，Shift 是键盘模拟扶持。经典和早餐分开记分。鼠标、合成回放和外部抓放的记录分列，均不代表临床效果。独立版不产生驾驶命令。

### E50 车旁版单独操作

1. 运行交付目录中的 `Start-E50-Breakfast.cmd`，只进入虚拟室内。鼠标对准右杆帽，出现 HOLD LEFT 后按住左键，等 GRIPPED 再向上拖。穿过门，接近 Z 4.5 米处右转约 90°，在 X 1.47 米附近松杆。按空格驻车，等约半秒，认准 DOCKED。坐标仅供这个仿真场景定位。
2. 按 B 领早餐。未停稳时应被拒绝。C 键属于原取杯任务。按住杯子直到抬起，拖到圆垫中心松开。确认后返回座舱，需回中重新握杆才能继续。停靠和握杆只在软件内模拟。
3. 反例为持杯按 Esc，中止后应为 0。松开 Esc，把指针移回窗口，空格重新驻车，等待 DOCKED 再按 B。车旁版不使用独立版的 D 或 R，超时需重新进入。

## 测量与数据

使用桌面局部坐标，+X 向右，+Y 向上，+Z 向前。模型和日志中的场景快照用米，规则输入和事件 x/y/z 用毫米，Y 指物体最低点。程序生成模型，抓取使用杯身圆柱、杯柄局部包围盒、吐司或茶盒的局部包围盒，移动时扫掠茶盒。601 咖啡、602 吐司、603 茶盒、604 果酱。正放，初始偏航为 0。固定种子仅平移出生位置，不改物体身份。无遮挡、侧面可取、必须推开分别对应 Clear、Side、Blocked。桌面鼠标是运动学练习，侧推把拖动量映射成导轨上的侧面接触点，报告实际位移，不推算力、质量和摩擦。

同侧新票据、确认接触、支撑、稳定至少 80 ms、托盘外抬升至少 25 mm、入区、主动放手是连续条件。第 0 关在原位放回。杯和吐司的中心容差为 33 和 22 mm。松手后以不超过 10 ms 子步下落，在目标面上方 3 mm 内，位置偏移不超过 3 mm、速度不超过 24 mm/s，维持 240 ms。均为本版游戏参数。外部持有由 A 判定，D 只更新独立展示模型。仅用外部连贯的 rest 帧判断落稳。新样本年龄 <45 ms，搬运观测间隔 ≤150 ms。失追、撤权、超时均不能用旧事件补分。

每局落盘到 `Application.persistentDataPath/GooseBreakfast/order-*.jsonl`。本机两个 Windows 包均在 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Game04-VirtualHand\GooseBreakfast`。同局的驻车终态另存 `.result.json`。时间列 ms 为开局后单调毫秒，activeMs 扣除暂停。attempt 自 1 起，slot 自 0 起。camera 与 table 记录各自世界位姿，局部几何见 cup、box、jam、bread、tray。按需保留记录在本机。首次可见时间没有独立视线测量，缺失观测不可由回放补齐。

汇总按输入、关卡、布局、手侧、种子、平台、构建、辅助、许可和时钟分组，完成率用有效完成局除以有效局。失焦中断和许可丢失保留在启动数和无效数中。主动放弃且有尝试的正常局计为有效未完成。编辑器 build 字段为零，跨版本比较应分批传入。

## 复验和接入

在 Tools/GooseCove 目录运行。PowerShell 脚本使用已安装的 SDK 和对应引用包，不下载依赖。

~~~powershell
node --test tests/rules.test.mjs tests/vectors.test.mjs
python -B -m unittest discover -s tests -v
.\tests\check-desktop.ps1 all -TraceDir .\traces
python -B breakfast_report.py --summary <指定的单局或多局日志>
python -B breakfast_pairs.py .\traces\breakfast-cleared.csv --out .\new-pairs
~~~

三组练习输入 none、fixed、on-demand 只含观察与操作。按 sourceSeq 逐帧给 B，不送未来轨迹和判分。比较两个实际回传文件用 `python -B breakfast_pairs.py --compare a.json b.json`。不代表已经应用 B 的策略。

Unity Test Runner 的 PlayMode 筛选 BreakfastPlayTests 和 GoosePlayTests，EditMode 筛选 W02SphereGripTests。独立构建方法 `-batchmode -quit -executeMethod GooseCove.Breakfast.Editor.BreakfastBuild.Windows -gooseOutput "<新目录完整路径>\GooseCove.exe"`，显式传入早餐和经典场景，不写全局构建列表。

A 的外部抓放使用单独桌根，首次 Start 前调用 BindExternal。传入已存在的相机、runId、session 和映射后的 epoch。先处理异常和驻车，再用 Read 传同一物理步最终事实，位姿为 table-m 下的直立物件底面，接触布尔值来自同物双侧支撑解算。start、hold、release、rest、cancel 与 open 分开，送入已对齐到 BreakfastTable.Now 的毫秒。不能把手掌位置当物件，不能让 D 写物理代理。详见 [C 的许可](Docking.md) 和 [经典适配](ClassicAdapter.md)。
