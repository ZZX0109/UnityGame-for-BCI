# W02 取放复盘与版本配对

起点为抓取分支 `e7ae8c2`。复盘仅在本地读取授权记录。示例是人工构造的输入和相应的期望结果，误解除、失追、卡桌等差异均刻意注入，不能据此推断哪一版真实体验较好。单杯检查和桌面 06 任务的规则单独保留。本工具将倒奶场景的杯和壶作为观察对象，取放阶段不影响倒奶计分。

## 运行

使用 Python 3.9+ 标准库，在 Tools/GripReview 内运行。每次指定一个尚不存在的输出目录。

```sh
python3 -B transfer.py --demo --out run-01
python3 -B transfer.py --manifest run-01/samples/study.json --out run-02
python3 -B transfer.py --log synthetic.ndjson --out legacy-01
python3 -B inhand.py --demo
python3 -B -m unittest discover -v
```

- `index.html` 是离线复盘页。切换物体、试次和投影，按左右键或点击曲线和阶段按钮定位。选择「首次异常」跳到当前试次最早的已识别异常。可下载同一代次前后各四步内的已有帧，不插值。原始手和显示手图层独立开关，仅读取预先算好的事件。试次 1 首次支撑中断在第 35 步，试次 9 在第 34 步模拟弹簧跟随失效。
- `results.json` 保存规则、阶段、逐步指标、分组和配对结果。仅用 `--log` 时输出 `grip-preview/1`，按物体与手分开看日志事件。缺测时不给试验结论。旧日志的手掌位姿、杯底高度和法线可能为空。
- `probes.json` 固定使用合成输入，含 V13 和 V19 的对照，独立于导入试次。浏览器底部的弹簧和时序表也只展示这两项合成实验。
- 仅演示模式复制合成样本到 `samples/`。实际记录、视频、试次结果和 HTML 仍可能含动作特征与时序。务必留在获准本地环境，勿提交仓库。

## 本地记录与同步

[训练入口](guarded-pour.md) 的抓取策略开关保持原有设置。两组都在放置训练桌前启用 BareHandContactCheck 的 Record Grip Evidence，或桌面参数 `-nlGripEvidence`。默认关闭。新字段只用于观察，不改变握持、评分、弹簧或碰撞。选择同一构建的两种策略，先保留至少两次独立静止输入更新，再开始任务。

1. 原有 `tracked-training/1` 每物体每物理步增加可选 `gripDetail`，仅模式 0 写入 `pour-evidence/1`。build 取应用版本与构建 GUID，practice 取训练模式。bottomMm 是倾斜圆柱最低点相对初始桌面的有符号高度。leftPalm、rightPalm 是有效追踪下的世界掌姿。leftNear、rightNear 是间隙不超过 6 mm 且法线点积最小的候选指对掩码，Dot 字段为对应点积，2 表示未测。候选和已确认指对分列。核对 Unity 跟踪、构建与代理数据后再解释。
2. 手部显示层按同一文件的 `bare-check/2` 左右侧物理步、epoch、jointSequence 联接 ContactFrame 的同侧 dynamicSequence。此处该序号是手的输入序号。要求唯一匹配、有效跟踪、当前帧、相同构建与刚性变换、相同接收时间及有效时钟。将原始手和修正手变换到物体的世界坐标。缺帧、复用帧或无法证明匹配时只画已知信息，不采用最近时间猜测。
3. 手手用双手指尖代理，手物用原始间隙，物桌用杯底高度。按规则容差统计超限频次、P95 和最长连续超限时长。穿杯候选是相邻有效指尖在杯沿以下从外径外侧跨到内径内侧或反向，外壁厚度按 W02 杯壶几何取 3 mm。不能当作真实网格碰撞。显示修正前后代理深度包含自碰撞，需与独立证据分开。突跳按每相邻两步最大关节位移超过 jumpMm 标记。
4. V11 可在同一日志附加独立测量行，例如下方的一行。area 取 lip、palm、digits，surface 取 proxy 或 mesh，phase 取 before 或 after。每个区域和阶段每步最多一行，负值表示压入。暂无实际蒙皮与解算后测量时，相关热区保持缺测。

```json
{"schema":"grip-surface/1","attempt":1,"id":601,"epoch":1,"hand":0,"step":22,"area":"lip","surface":"mesh","phase":"after","valid":true,"gapMm":-0.3}
```

## 试验单与标注

复制合成的 `samples/study.json` 结构，在本地建立独立试验单，所有路径须在试验目录内。通过 `--rules` 指定预先冻结的 [场景规则](transfer_rules.json) 副本。试验协议为 `grip-study/1`，每个文件只接受一种 source，可用 synthetic/test、Unity/batch-simulation、XRHands/inferred。

- runs 中每行由 run、attempt、id、hand、epoch、policy、build、log、sha256 绑定。SHA-256 取日志完整字节，每个文件、物体、手、试次组合只能使用一次。hand 用 0 左、1 右。quietThrough 是动作前静止基线末步。task 可为 normal、negative、obstruction、early、drag、gap、handoff。示例中的缺测计划保留 missing 字段。
- operator、day、device、setup、pair、repeat、calibration、order、restS 均为非负整数。operator 是匿名编号，day 为日序号，setup 对应事先冻结的安装、坐姿、手部标定协议、目标位置、几何、辅助和时钟设置。组内只有策略允许不同。order 为 1 或 2，轮换 AB 与 BA。配对要求同人、同日、同 pair。重复测量按同人、相同任务、手、设置、策略、模式及 repeat 逐日比较。缺测、设备或构建更改及不一致的辅助条件不作直接差值。
- mode 为 assessment 或 practice，assisted 固定初始辅助状态。评估拒绝中途变更。练习可用 actions 记录 step 和 kind，类型有 hint、assist、independent、reset、retry。复位或重试前须确认无人持有，物体已回到桌面初始位置容差内。复盘只验证已观察到的安全复位，不移动真实物体。含提示或切换的试次独立标为 mixed。失追、计分暂停或恢复时暂停有效计时，静持需重新积累。
- V14 与 V17 的 annotation 重复 build、attempt、id、hand、epoch、sha256。在授权设备上，先固定同步标记，由两位观察者独立看视频标注，再录入 `source=observer`、video 相对路径、videoSha256 和 windows。工具确认视频文件存在、非空、摘要一致，无法自动证明观察者独立或对时准确。缺录像和冲突保留未知。合成样例使用 synthetic。
- 每个窗口含首尾步 first、last、task 和 events。每个事件需 step、reader1、reader2。两者可标 grasp、carry、place、accident、lost、unknown、avoid。相同任务窗口禁止重叠。冲突或失追回看后仍无法判定则保留 unknown。不能按程序释放原因推导标注。
- carry 首步标 grasp 或 carry，要求持有、有效抬高和足够位移。全部解除必须逐项对应 accident 才计入。一次搬运多次意外计 broken 一次，同时按总次数记录 unexpected。换手、缺步和未匹配解除另报未知。avoid 首步标 avoid，统计窗口内任何误抓和正确拒绝。open 首步标 place，确认前一步仍持有，覆盖不少于 lateMs，测量首次松手时延。迟放与一直未松开都计 late，未松开另列 neverReleased，不补零。统计分母为各自可判窗口，P95 仅用已观察到释放的样本。
- 版本配对以 broken、falseGrab 和 late 对应分母相同为前提。指标方向冲突时保留 unknown，单列原因与逐项差值。orderCounts 供复核顺序，pairCounts 含未测和未判定。配对等级只比较这些工程指标，动作完成独立报告。

## 阶段与数值约定

V16 独立标记接触、确认持有、抬升、静持达标、搬运、放稳、解除、完成。沿用带单位的候选工程阈值。抬高至少 10 mm，速度不超过 30 mm/s 连续静持 180 ms，水平搬运至少 50 mm。杯底离桌在 ±3 mm 内并且低速持续 100 ms 后允许解除，解除后再观察 100 ms。拖行、放稳不足、换手或提前解除均不能算成功。每阶段记录物理步和累计有效毫秒，按 physicsDt 积分。失追和中止单列。

V18 分开统计噪声基线和静持阶段。对有效、未辅助的位置求相对均值三维 RMS，对四元数统一半球并按归一化均值求最短角距离 RMS。以掌旋转逆变换作用于物体相对掌心的位移，计算相对每段首个有效样本的滑移距离 P95，缺掌姿不推断。世界手和物体位姿、原始时间、独立样本数和滑移曲线保留在本地结果中。缺步后重新建立相对原点。静持阶段与倒奶任务计分独立。

V13 在水平一维下复用弹簧加速度上限 35 m/s²、偏差阈值 25 mm 和半隐式积分。四档步长、三档移动速度、平移／急停／受阻三种情景、基线与四个单因素扰动共 180 组。每次仅改变刚度或阻尼，倍率 1 为回退配置。V19 用相同镜像合成轨迹、两侧手、四种输入频率、三种物理频率和正常／80 ms 停更共 48 组。展示每个事件的输入编号、物理步和延迟。两项均是简化验证，PhysX、真实碰撞、松手意图及设备时延另验。

## G05 掌内回放

`python3 -B inhand.py --input sample.ndjson` 读取 `inhand-probe/1`，格式可从 `inhand.demo()` 取得。五项分别是 rotate_cylinder、rotate_box、regrasp、finger_walk、grip_switch。按 task、hand、attempt、object 配对，同一物理步要求同一时钟与 15 个相同的手指三维输入毫米值。逐步输出最小有符号代理间隙与支撑有效性。先查 firstIntrusion 和 firstUnsupported，再看触点与动作完成是否一致。未观测不报接触合格。五组示例由合成输入组成，真实执行器仍需导出成对记录。

## D05 原生事件对照

使用 g++ 和 C++17，在同目录运行 `python3 -B benchmark.py --copies 1000 --rounds 25`。脚本在临时目录编译两个版本。先由 grip_review.parse 校验、去重并按组归一化，再由 C++ 独立比较持有手集合。中间 TSV 首行固定为 grip-events/1 加 group、step、epoch、owner、second，组号从 1 连续递增，同组物理步严格递增，所有输入为十进制有符号 64 位整数。输出组号、步号、解除前后手掩码与跨代标记。跳步不推断，双手同时解除仅一条。不同步的组不混合。C++ 进程不读取视频或原始设备日志。

云端一次运行使用 Linux x86_64、AMD EPYC 9V74、4 核配额、16 GiB 内存上限、g++ 14.2.0。输入为随附合成日志重复 1,000 次。每次 18,000 行，5,000 次全解除、1,000 次仍持有、1,000 个缺步，逐项与 Python 对照一致。以下是该环境一次运行数据。

| 编译 | 每轮中位数 | 每轮 P95 | 进程峰值 RSS |
|---|---:|---:|---:|
| -O0 | 7.509 ms | 10.135 ms | 2416 KiB |
| -O2 | 1.084 ms | 1.416 ms | 2364 KiB |

计时包括打开 TSV、读取、解析和生成事件，不含编译、Python 预处理和终端写出。25 轮共享文件缓存。峰值取 Linux VmHWM，无法读取时留空。跨电脑、实际数据量及端到端耗时需另测，不能据此估计头显帧耗。
