# RH5DG2 第五轮 · 从桌面抓起到松手重抓

2026-12-15 · Unity 2022.3.62f3c1 · Windows x64 · 离线右手台架

开发分支 `codex/rh5dg2-fifth-pass` 从第四轮 `48e32ef891c1488b5ec50dad20f027344cdb9033` 建立。场景、录制和构建标记运行代码 `b6b2be2d627bd5e5cae58288fd349fdcf6b25eae`。后续提交归档场景、文档和证据。全程没有连接机械手、PICO 或触觉设备。

## 先试一次

1. 保留 Windows 目录结构，启动 InspireG2Lab.exe，点右上「R5 自由操作」。编辑器入口为 Neuralife → Inspire G2 → Open Lab。只检出源码时按 [资产说明](Sources.md) 准备手部网格，桌面包已带完整模型。
2. 选「通孔球」，点「引导全流程 · 可重抓」。操作从物体独立静置、手指悬空开始。引导依次下探、合拢、抬升、搬运、掌内平移、转动、交替换指、落桌、张手和撤离。默认速度下球体一轮约 47 秒。可切换 2 倍速、暂停和单帧，或随时接管。
3. 搬运后点「跟随物体」。观察黑色标记、右侧累计有向角、指尖冲量和空中再接触。交替回程中一根指的负载降到零，其余两指继续支撑。右键拖动观察，滚轮缩放。全景中可对照腕部与桌面。
4. 等「已撤离」后再点引导。手会按当前落点重新定位并搬往另一侧。两次操作之间不要重置场景或切物体，这些按钮会新建试次。
5. 选择「凹面线轴」看穿孔和轮缘。该几何适合绕孔轴往复操作。需要整圈旋转时选「标记球」或「通孔球」。

![通孔球换指](EvidenceR5/screens/seq_bead_swap.png)

## 手动控制

- 左上 X、Y 滑块设定下一次新起点，点「重置场景」生效。默认起点为原点。改变起点不会在正在执行的操作中传送物体。
- 张手悬空时点「上方对齐」，等实际抓取中心停稳，再点「降至台面」。点「三指合拢」，观察拇、食、中三指均有负载，再点「抬升 / 撤离」。独立移动抓取中心 X、Y、Z 可改变搬运方向与高度。坐标以仿真世界的毫米为单位，Z 向上。
- 保持中心不动，调节掌内平移（−4 至 +5 mm）与指尖转角（±15°），或点单次、正向及反向换指。滑块为指尖目标，实际物体角度从姿态计算。指尖换指时停止或改变支撑条件可能造成滑落。全程累计角包括松手后的余转，实验值单独按阶段截取。
- 放下时先归中，降至桌面后张手，再抬升。失抓后先张手、撤到物体上方，再重新对齐。调低摩擦可复现无法抬升。系统不会在握空时把物体吸到手上。
- 如需记录，选定物体和起点后先点「重置并录制」。结束后点「停止录制」，顶部「原样回放」和「重新计算」使用当前录制路径。文件保存到 Unity 持久化目录的 InspireG2 子目录。v5 记录为软件手动指令通道，含 13 个关节命令、腕位、物体速度与姿态、接触负载、网格查询计数和当前操作。所有引导、测试与手动输入均为离线数据。

## 物理链与约束

[HandlingPanel](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/HandlingPanel.cs) 将实际落点用作手的对齐参考，根据实测仿真接触、到位和超时控制引导进度。[FingerWalk](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/FingerWalk.cs) 生成拇、食、中三指的局部指腹目标，复用 DexterousPose 的阻尼最小二乘和原机械链求解关节命令。手腕中心限速 160 mm/s，姿态固定。40 Hz 下一个球体换指周期包括 40 帧做功、食指和中指各 32 帧卸载回程与再加载，反向时交换顺序。若下一指即将卸载而三指未重新承载，或失去对向支撑、碰到桌面，控制器停止换指。

[DexterityWorld](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/DexterityWorld.cs) 从反馈关节和实际腕位建立 38 个接触采样球。物体独立积分重力、惯性、法向和切向冲量。最大子步 1 ms，每子步 12 次约束迭代。有限指腹斑块提供受载荷和摩擦系数限制的扭转阻力，解析球与桌面接触时另有有界滚阻。没有物体目标轨迹、父子绑定或切换物体到运动学模式。测试质量为 24 g，默认摩擦系数为 1.1。离散接触允许有限压缩，右侧显示本帧最大侵入和法向冲量。

[MeshWorkpiece](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/MeshWorkpiece.cs) 为线轴和通孔球分别生成 2,560 个顶点、5,120 个三角面，由有向四面体积分得到体积和惯量。两件物体的孔径分别为 14 mm 和 7 mm。显示和碰撞共享同一几何定义。[TriangleSurface](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/TriangleSurface.cs) 用包围盒层次结构裁剪候选三角面，处理面、边、顶点及凹角。桌面按实际顶点构造最多四点的支撑集合。通孔球早期第 810 帧出现边界等距误差导致的漏采，已保留遍历中的全局最近候选，并用接缝附近 81 个采样位置作回归。

## 复验结果

| 试次 | 帧数 | 水平搬运 | 固腕平移 | 有向旋转 | 换指后重新承载 | 最大侵入 |
|---|---:|---:|---:|---|---:|---:|
| 标记球 | 1,878 | 85.59 mm | 5.001 mm | 先 +18.87°，再 +428.56° | 24 | 1.147 mm |
| 通孔球 | 1,878 | 85.59 mm | 5.000 mm | 先 +18.87°，再 +428.61° | 24 | 1.124 mm |
| 线轴 | 898 | 85.59 mm | 4.999 mm | 先 +19.57°，再 −39.57° | 4 | 1.156 mm |
| 偏置球往返 | 1,385 | 85.59 mm | 5.003 mm | 先 +18.87°，再 −117.48° | 6 | 1.150 mm |

- [标记球](EvidenceR5/sequence-audit.json) 抬升 70.00 mm，固定腕时累计有向旋转 447.43°。换指段单独用角速度积分为 428.48°。食指、中指各重新承载 12 次，最大中心偏移 0.480 mm。按实际反馈关节重算指腹位置，检查接触间隙、对向夹角、冲量及动量关系。
- [通孔球和线轴](EvidenceR5/regrip-audit.json) 的换指事件要求指尖确实卸载、有间隙、发生移动并重新承载，两根支撑指保持接触。通孔球换指段角速度积分 428.66°，网格接触累计 107,211 次。线轴为 46,540 次。计数按子步累计，同一个接触可重复出现。
- 偏置球从 (12, −43) mm 出发，落桌后所有手指完全卸载，手腕撤离 80 mm，按落点重抓同一物体、再次抬升 65.00 mm，搬回 85.77 mm，终点离起点 0.130 mm。期间没有重置仿真会话。
- 四段共 6,039 帧。按原始输入逐帧重算，Unity 报告最大位置差和角度差均为零。四段掌内操作期间腕位漂移均为 0 mm。以上结果只适用于已列试次，未估计未知物体成功率。

## 验收与复算

[EditMode](EvidenceR5/R5Edit.xml) 114 项通过，缺少外部采集文件的 ReplayRecordedHandContact 跳过。另用 240 帧合成配对输入运行 [公共回放](EvidenceR5/R5shared.xml)。[PlayMode](EvidenceR5/R5Play.xml) 7 项通过，包括不同起点引导抓取、原地再次抓取与实际渲染节点检查。反例覆盖张手、偏空、零摩擦、失撑、串场和录制跳帧。[第五轮 Python 测试](EvidenceR5/sequence-tests.txt) 33 项，前几轮分别 32、20、12 项。测试范围是灵巧手相关程序集及共享裸手回放。没有运行整个仓库的测试或 Android 构建。

从项目根目录用 PowerShell 运行以下命令。标准库脚本使用已提交的 [原始录制](EvidenceR5/recordings.zip) 和 [标记球轨迹](EvidenceR5/sequence.csv)。重新生成时，按 [README](README.md) 设置 Unity 环境，设置 `$env:G2_SHA = git rev-parse HEAD`，执行 EditMode 下的 SequenceTrials，再对 Results/InspireG2 运行同样检查。

```powershell
$t = 'Tools/InspireG2'
$e = "$t/EvidenceR5"
$dst = Join-Path $env:TEMP ("G2-" + [guid]::NewGuid())
Expand-Archive "$e/recordings.zip" -DestinationPath $dst
python -B "$t/check_sequence.py" "$e/sequence.csv"
python -B "$t/test_sequence.py" "$e/sequence.csv"
python -B "$t/check_regrip.py" "$dst/spool.jsonl" "$dst/reacquire.jsonl" "$dst/bead.jsonl"
python -B "$t/verify_record.py" "Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json" "$dst/sequence.jsonl" "$dst/spool.jsonl" "$dst/reacquire.jsonl" "$dst/bead.jsonl"
```

[构建哈希及双分辨率检查](EvidenceR5/build.json) · [录制哈希](EvidenceR5/handling-records.json) · [共享输入](EvidenceR5/shared.json) · [线轴实拍界面](EvidenceR5/screens/seq_mesh_hold.png)

### 适用范围

三指操作，腕部可平移且方向固定。线轴只验证了绕孔轴的往复运动。复杂碰撞覆盖采样球对刚性三角网格、网格对水平承托面的离散计算。可读取 CPU 可访问的 Unity Mesh，但界面只提供上述三个工件。没有实现任意网格间连续碰撞、形变、自适应未知物体抓型或真实力觉。高速操作、形状突变、极低摩擦和边缘抓取可能导致滑落。手部碰撞采用离散代理，视觉网格与物理接触面有差异。
