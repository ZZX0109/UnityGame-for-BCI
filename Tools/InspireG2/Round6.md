# RH5DG2 第六轮 · 五指自主抓取与六自由度腕部

2026-12-15 · Windows x64 · Unity 2022.3.62f3c1 · 离线右手仿真

分支 `codex/rh5dg2-sixth-pass` 从第五轮 `febd7e104abb52edd2ce804e0ef9e59e10875745` 建立。运行代码、录制及场景版本为 `3c6ce81ff04025730f775f1db82f9ffc2fc021e9`。后续提交保存生成的场景、复验说明和结果。本次未连接机械手、头显或真实触觉设备。

## 操作

1. 保留 Windows 目录，启动 InspireG2Lab.exe。右上点 **R6 五指抓取**，选圆柱、椭圆柱、圆角方柱、细腰轴或八棱柱。首次建议用默认圆柱。Unity 编辑器可从 Neuralife → Inspire G2 → Open Lab 进入。仅检出源码时按 [来源说明](Sources.md) 准备手部网格。
2. 点 **五指自主抓取**。手会根据工件当前位置和长轴对齐、下探、闭合，确认五指连续承载后抬升，分两段搬运，再依次绕 X、Y、Z 转腕。回正并确认落桌后才张手、撤离。正常一轮约 16.5 秒。随时可暂停、单帧、接管。点「接触近景」看指腹冲量和工件标记，右键环绕、滚轮缩放。
3. 改宽度（32–50 mm）和水平朝向（±90°）后点「应用并复位」。切换工件或挡板也会重置试次。右侧法向冲量使用 mN·s，颜色标记对应指腹是否真实参与当前模拟接触。模拟冲量无法换算为人的真实握力。
4. 手动操作时，先点「上方对齐」，待抓取中心稳定后下探、合拢、抬升。**抓取中心**模式适合原地调工件方向。**腕部基座**模式可固定腕位、单独改变腕姿，或固定姿态独立平移。三轴角度相对于本次对齐姿态，应用次序 X、Y、Z。工作区限制以抓取中心为准，越界时停止相应运动。抬升、下探和自动流程会切回抓取中心控制。
5. 网格挡板实验可选宽 41 mm、朝向 0° 的圆角方柱。打开挡板，自动抬升后点接管，抓取中心 Z 设 100 mm，X 移至 74 mm，沿 +Y 缓慢接近孔框。工件中心 Y 约 91 mm 首次接触，缓慢向 −Y 后撤。对照组把 X 置零、Y 方向对准孔中心。持续强推可能脱手。挡板针对工件，手部自身与孔框没有完整的碰撞约束。
6. 要留存输入，选定工件后点「复位并录制」，完成动作后停止录制。顶部「原样回放」和「重新计算」读取当前 JSONL。文件位于 Unity 持久化目录的 InspireG2 子目录。来源 MANUAL 表示使用软件关节命令通道，具体动作与自动阶段保存在 setup.request，绝无设备测量。第五轮的掌内平移、换指和连续旋转仍在「R5 自由操作」中。

![五指抬起工件](EvidenceR6/screens/five_lift.png)

## 算法与边界

- [AdaptiveGrip](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/AdaptiveGrip.cs) 读取工件网格在各指腹位置的截面。拇指接近运动学奇异位形时先对齐其接触面，其余四指按真实关节链做阻尼最小二乘求解。沿用 13 个驱动及从动关节。各指分别调节开度，上一帧的法向负载限制压缩修正。拇指与其余四指对向。五指均有指腹负载连续 12 帧才允许自主抬升。
- [控制界面与流程](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/AdaptivePanel.cs) 使用仿真内已知几何与姿态。自动流程有到位、载荷、触桌、支撑丢失和超时判断。物体由重力和接触冲量独立积分，控制器不改物体轨迹。工件统一长 104 mm、质量 24 g，测试摩擦系数 1.1。运行时分辨已知形状和连续尺寸，尚未覆盖任意未知物体的视觉识别或无先验抓型规划。
- [DexterityWorld](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/DexterityWorld.cs) 以世界 Z 向上、SI 单位、四元数 xyzw 记录。每秒 40 帧，物理子步最长 1 ms。位置限速 160 mm/s，姿态限速 48°/s。指腹接触点的切向速度含腕部角速度贡献，斑块扭转摩擦按相对旋转计算。记录的 padMask 只计指腹，mask 还可包含近端和手掌。
- [TriangleSurface](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/TriangleSurface.cs) 在网格局部空间对球面指腹和指节代理做连续扫掠，持续接触使用既有接触流形。考虑三角面、边和顶点。工件转动时子步内的相对路径按端点弦近似。手部用 38 个球采样，未对机械手所有显示三角面做碰撞。
- [MeshSweep](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/MeshSweep.cs) 使用两棵包围盒层次树裁剪候选三角形，对相对平移与最短弧旋转求首次边界接触。[MeshGate](../../Assets/VirtualHand/Experiments/InspireG2/Runtime/MeshGate.cs) 在撞击时分割积分，按碰撞点力臂计算冲量，再检测剩余时间。默认距离容差 10 μm，迭代用尽或不收敛时保守停步并计数。单段超过 180° 需切分。初始完全内含且边界不相交、软体变形和任意多物体堆叠均不在本轮验收范围。可动工件对静态孔框已接入场景，两运动网格在算法测试中单独验证。

## 结果

[独立复算](EvidenceR6/adaptive-audit.json) 使用真实反馈关节量重建五个指腹的位置，核对截面间隙、法向对向、冲量、腕部平移与姿态的三维独立性，以及落桌与释放。五段各 667 帧，共 3,335 帧。表中角度误差为物体相对腕部从转动前到转动中的最大增量差，界面另显示与当前目标姿态的瞬时差。

| 工件 | 宽度 / 初始朝向 | 抬升 mm | 水平搬运 mm | 最大中心偏离 mm | 转腕跟随误差 | 峰值侵入 mm |
|---|---|---:|---:|---:|---:|---:|
| 圆柱 | 44 mm / 0° | 82.22 | 96.01 | 0.220 | 0.036° | 1.176 |
| 椭圆柱 | 38 mm / 25° | 82.19 | 96.01 | 0.188 | 0.033° | 1.178 |
| 圆角方柱 | 47 mm / −31° | 82.25 | 96.01 | 0.251 | 0.023° | 1.297 |
| 细腰轴 | 46 mm / 12° | 82.20 | 96.01 | 0.272 | 0.033° | 0.920 |
| 八棱柱 | 40 mm / −18° | 82.27 | 96.00 | 0.273 | 0.030° | 1.311 |

- 五种工件分别在抬稳后至回正的 281/281 帧同时满足五指承载与几何条件。三条旋转轴各测试 26°。逐帧重新计算与录制的最大位置、角度差均为零。另以五组宽度和朝向（34/−36°、48/61°、39/−57°、42/37°、49/71°）在实际场景跑通自动流程。固定腕位转动、固定腕姿移动、零摩擦无法搬运的独立用例通过。上述为指定试次，不能外推到任意物体。
- 五个工件均以 12 m/s 平移、30 rad/s 自旋，25 ms 跨越厚 7 mm 的孔框。对准孔时贯通，偏置后首撞时间为步长的 0.303300，即约 7.58 ms，发生反弹。五组均未触发保守停步。另一次双 5,120 面试验实际检查了 2,002 对三角面。场景中夹持工件接触孔框时五个指腹仍有载荷，物体中心 Y 为 90.96 mm，后撤成功。

![工件接触孔框](EvidenceR6/screens/five_rim.png)

初测发现椭圆截面在不稳定方向滚倒，改为长轴水平放置。转腕试次曾在圆柱和细腰轴上失抓，修正了指腹接触点切向速度和相对扭转摩擦。后续发现下降终点仍有约 0.2 mm 间隙，已增加支撑检测和有限下探。桌面交付中保留了早期失败 XML。

## 复验入口

[EditMode](EvidenceR6/R6Edit.xml) 139 通过、1 项缺少外部录制而跳过。另将 240 帧合成输入交给该 [共享回放测试](EvidenceR6/R6shared.xml)。[PlayMode](EvidenceR6/R6Play.xml) 11 通过。[Python 检查](EvidenceR6/adaptive-tests.txt) 本轮 14 项，前几轮合计 97 项。范围为灵巧手相关程序集与共享裸手回放。未执行整个 Unity 仓库回归、Android 构建或硬件测试。

从工程根目录解压 [五段录制](EvidenceR6/recordings.zip) 并复算。也可在 Unity Test Runner 重跑 AdaptiveTrials 后将下方的 $dst 替换为 Results/InspireG2。生成场景前按 README 设置 G2_SHA。

```powershell
$t = 'Tools/InspireG2'
$dst = Join-Path $env:TEMP ("RH5-" + [guid]::NewGuid())
Expand-Archive "$t/EvidenceR6/recordings.zip" -DestinationPath $dst
python -B "$t/check_adaptive.py" $dst
python -B "$t/test_adaptive.py" $dst
$files = (Get-ChildItem "$dst/adaptive-*.jsonl").FullName
python -B "$t/verify_record.py" "Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json" @files
```

[Windows 构建与截图核验](EvidenceR6/build.json) · [录制清单与哈希](EvidenceR6/adaptive-records.json) · [第五轮兼容性复算](EvidenceR6/sequence-audit.json)
