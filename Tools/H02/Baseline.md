# LL01-H02 · 运动学回归与镜头复现

## 检查边界

工程基线为 `f4c68351d2f2f33ead0650d0aa91c57c7f0977d4`。本页的 32 组动作与 46 组蒙皮足底测量只覆盖原版 Atlas、Iris。H02 新模型各自的骨骼、蒙皮与接触验收看 `H02MeshAudit` 输出。两者分开统计。运动学、仿真与几何精度均不能代替现场体验或临床验证。

## 为什么需修正限位记录

旧版 `LegChain.Forward` 先在原数组截断角度，再把 `limited` 无条件设为假。旧版 `HumanStudy` 的 `knee_deg` 是大腿、小腿两段方向向量的夹角，包括模型静息弯曲。模型几何夹角与相对站姿的 FK 指令角不是同一量。旧版 [运动 CSV](../../ArtSource/UnifiedHuman/Evidence/motion.csv) 按原样保留。

修正后每次 FK 解算前保存 `requested`，原数组 `angles` 仍保存实际应用值。结果 `limitMask` 以第 0 至 6 位依次表示髋屈伸、外展内收、轴向转动、屈膝、踝背跖屈、内外翻和前掌。请求恰在边界上时不触发限位。越界或非有限的内部调试值会置位，后者回到零角度。外部数据仍由原有 `IBodySource` 入口检查。IK 沿用独立的踝部目标误差判据，不沿用上一帧的 FK 命令记录。运行时沿用原有的关节旋转次序、两段 IK 和跑台轨迹，跑台表达式抽取为共用纯函数。

`motion.csv` 的前 11 列不变，`limited` 和 `knee_deg` 表示左侧末帧。后面依次增加求解方式、两侧膝请求和应用角、两侧位掩码、右侧限位、右侧几何夹角。IK 的请求、应用和掩码列为空。结果中的 `maxSupportGap_mm` 是原始采样器在指定支撑时段的最大绝对垂直距离。新增 `baseline-summary.csv` 单独报告穿地、正向间隙和水平漂移。

| 原版模型 | 静息夹角 | 末帧请求 | FK 应用 | 末帧几何夹角 | 左侧掩码 | 左侧限位 |
|---|---:|---:|---:|---:|---:|---|
| Atlas | 6.846° | 200° | 130° | 135.312° | 8 | True |
| Iris | 7.449° | 200° | 130° | 136.046° | 8 | True |

本轮 32 行与旧 CSV 的原 11 列逐项比较，只有两行 `limit` 的 `limited` 从 False 变为 True。原版 `contact`、`limit` 和 `cross` 保留自由 FK 穿地或交叉预警反例。原反例中 Atlas 强制跖屈穿地 95.155 mm，Iris 为 87.875 mm。未将这些反例记作正常支撑，也未通过抬高人物消除它们。

## 复跑

Unity 2022.3.62f3c1，固定同一绝对工程目录。使用 Unity Test Runner，也可在两个独立批次运行以下参数。不要给测试命令附加 `-quit`，不要与交互 `-llStudy` 同时使用。PlayMode 数据目标是新目录，防止覆盖历史证据。

~~~text
-batchmode -projectPath "<Project>" -runTests -testPlatform EditMode -testFilter Neuralife.LowerLimb.H02.Tests.H02LegChainTests -testResults "<Root>/edit.xml" -logFile "<Root>/edit.log"
-batchmode -projectPath "<Project>" -runTests -testPlatform PlayMode -testFilter Neuralife.LowerLimb.H02.Tests.H02BaselineMotionTests -llH02Evidence "<Root>/play2" -testResults "<Root>/play.xml" -logFile "<Root>/play.log"
python -B Tools/H02/check_baseline.py "<Root>/play2"
~~~

- EditMode 共 12 项，覆盖双侧 7 轴上下限、镜像与旋转顺序、多通道同时越界、IK 不可达和恢复、非法输入、轨迹和跑台相位。
- PlayMode 第一项按旧 `HumanStudy` 的实际 16 个用例调用原动作采样路径，两个体型各 61 帧。第二项读取原预制体，逐帧通过 `SkinnedMeshRenderer.BakeMesh` 验证动画变形后的足底。14 种动作中有 9 种左右各跑一次，共 46 组、2,806 帧、5,612 个足部采样、3,300 个支撑足采样。按场景命令驱动实际求解和蒙皮，测试中的离散采样不计入渲染速度或设备时延。
- 每次连续支撑从固定的足底材料点建立 XZ 锚点。跑台支撑补回该时刻的传送带行程。解除支撑后清空锚点。此指标未穷尽足底每个接触点。支撑期间底面低于地面超过 2 mm、离地超过 2 mm 或漂移超过 5 mm 会失败。
- 首轮 `play1` 在 Atlas 的坐站转换报告 39,555.13 mm 漂移。原因是测试端把已含 FBX 长度比例的顶点再次用 TransformPoint 施加 104.299355 倍缩放。例证为抬腿时同一足底分别读出 36,074.98 mm 与 345.8793 mm。改用 `BakeMesh(false)` 配合单位比例的世界旋转和平移后，所有阈值保持原样。本轮 `play2` 两项通过。最大穿地 0.00047 mm、离地 0.00037 mm、水平漂移 0.00033 mm、与原 `ISoleProbe` 差值 0.00025 mm、IK 误差 0.00060 mm，反映确定性仿真内的一致性。

## 影片与同镜头对比

先构建两个 H02 预制体。使用带图形设备的 Unity 批处理进程，每次提供独立空目录。所有预览均为离线相机渲染，不能作为 PICO 性能样本。

~~~text
-batchmode -quit -projectPath "<Project>" -executeMethod Neuralife.LowerLimb.Editor.H02Film.Preview -h02Output "<Root>/preview" -logFile "<Root>/preview.log"
-batchmode -quit -projectPath "<Project>" -executeMethod Neuralife.LowerLimb.Editor.H02Film.Capture -h02Output "<Root>/film" -logFile "<Root>/film.log"
-batchmode -quit -projectPath "<Project>" -executeMethod Neuralife.LowerLimb.Editor.H02Film.Stills -h02Output "<Root>/stills" -logFile "<Root>/stills.log"
~~~

`Preview` 只输出 14 个关键帧。完整动作须看 `Capture` 的 420 帧序列与 `timeline.csv`。每段 30 帧，步行段两个步态周期，站姿与坐姿段环绕相机。每帧通过 `ApplyTrial` 调用实际 FK 或足部 IK、关节修形与蒙皮。固定 LOD0，双列各 640×720，先按两倍线性分辨率与 4 倍 MSAA 渲染再缩小。左侧成年女性，右侧成年男性。下列命令在影片目录执行，要求 FFmpeg 支持 libass 并有可用中文字体。

~~~text
ffmpeg -framerate 15 -start_number 0 -i frame%04d.png -vf ass=motion.ass -c:v libx264 -crf 16 -pix_fmt yuv420p -movflags +faststart -an H02.mp4
~~~

`Stills` 在 `H02` 和 `Legacy` 各输出 13 个视角 × 3 组光照。旧基线按 Iris、Atlas 顺序临时接入同一适配器，使用相同动作、相机位置、焦距和灯光。原始预制体不会写回。两套使用相同的中性、明亮和冷暖环境模拟。第三组是虚拟灯光模拟，不代表有实景 HDR 环境或真机验证。参数与对应帧记录在 `comparison.csv`。
