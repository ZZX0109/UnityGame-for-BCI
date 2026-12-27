# Biomechanics Lab · 离线上肢负载实验

**[历史数据核对与冻结验证](Validation.md)**　B08、B13、B20 在离线工具中分别处理方案、输入证据和留出误差。运行 `python -B history_probe.py` 复核已有软件轨迹，或运行 `python -B validation_demo.py --out check-01` 查看合成输入。

**[多模态与工程对照](Study.md)**　运行 `python -B study.py --out study-01 --physics`，打开生成的 `index.html` 核对多路时钟、跨日回放、手套几何、座位可达性及支撑负载。仅使用合成夹具。

**[七自由度动态模型与三维回放](Arm7.md)**　安装下方物理依赖后运行 `python arm_lab.py --out reach-01 --physics`。可分别比较支撑条件和已知合成轨迹下的激活延迟。升级后的模型拥有独立输入协议，下面的单肘工作台仍保留原接口。

## 单肘准静态工作台

固定上臂和腕部，估算肘部维持指定角度所需的净力矩。用同一已知载荷改变支撑点，检查几何与力矩，再做肌群分配。所有默认量都是合成参数。工具只读输入文件，不连接硬件，不写入 Unity 骨骼，不输出诊断或个人肌力。

## 运行

在本目录打开终端，使用 Python 3.12。输出目录须为新目录。打开生成的 `index.html` 选择角度和支撑位置，`results.json` 保存模型参数、逐行计算、排除项及敏感性结果。仅运行基础模型和工作台时只需标准库。

```sh
python lab.py --out demo-01 demo
python lab.py --out demo-02 demo --kg 0.5 --support-n 26
python -B -m unittest -v
```

要运行物理验证和留出比较，在项目外建立虚拟环境，激活后再运行。未安装对应依赖时，相关测试会显示跳过。

```sh
python -m pip install -r requirements-physics.txt
python -B -m unittest -v
python lab.py --out sim-01 demo --physics
```

`sim-01` 还包含可直接加载的 MJCF、`simulation.json`、两端共用的 `pinch-drive.csv` 和物理校验图。Unity 导出与对比命令见 [Unity 独立回放](Unity.md)。若工作站限制本地 HTML，可在生成目录用 `python -m http.server 8000 --bind 127.0.0.1` 查看获准的测试样例。

## 一条可复算的设计对照

| 项目 | 设定 |
|---|---|
| 几何 | 肘在原点，前方为 +x，上方为 +y。肘完全伸直向下是 0°，正方向屈肘。上臂竖直，腕部保持中立。 |
| 肢段 | 前臂长 0.26 m、质量 1.1 kg、质心位于长度 43%。手部质量 0.4 kg，质心距腕 0.08 m。 |
| 外力 | 手持 0.5 kg 载荷作用在手部质心。分别无支撑、在前臂 40% 或 80% 位置施加 10 N 竖直向上反力。 |
| 扫描 | 0 至 145° 每 5° 一组，共 90 行静态样例。每个目标都有腕部前伸与垂向位置。目标轨迹限于单自由度圆弧。 |
| 假设范围 | 双侧肢体统一投影到同一矢状平面。理想化作用点均在前臂延长线上。上臂位姿、握持姿势或外力方向变化时应另建模型。 |

更改几何时，将以下 JSON 保存为 `arm.json`，执行 `python lab.py --arm arm.json --out custom-01 demo`。字段未给出时沿用合成默认量。该配置对一次运行的两侧均有效，实测两侧不同时分开计算。选用的几何须使扰动后质心与支点仍在前臂上。

```json
{"length_m":0.26,"forearm_kg":1.1,"forearm_com_fraction":0.43,"hand_kg":0.4,"hand_com_offset_m":0.08}
```

- 平面正解为 `r(d) = (d sin q, −d cos q)`。腕部反解为 `atan2(x,−y)`，检查目标半径和关节限位。雅可比 `J = (d cos q, d sin q)ᵀ`。阻尼单步用 `Δq = JᵀΔp/(JᵀJ + λ²)`，过小分母和越界目标会被拒绝。
- 力对肘的有符号力矩为 `x Fy − y Fx`。所需肌力矩为 `g sin(q) Σ(m d) − Σ(x Fy − y Fx)`，其中质量和仅包含两段自重，手持载荷单列外力，`g = 9.80665 m/s²`。不含惯性、手指接触和关节反力。
- 90° 时，自重项为 `9.80665 × (1.1 × 0.26 × 0.43 + 0.4 × 0.34)`。加入手持载荷后无支撑约 4.207 N·m，近支点约 3.167 N·m，远支点约 2.127 N·m。反力过大时可能反向，排序采用净力矩绝对值。
- 在 90° 分别对质量 ±10%、前臂质心比例 ±5%、肌肉力臂 ±10%、容量 ±20%、近远两处支点各 ±10 mm 做 64 组端点扫描。输出净力矩和最大容量占比。力臂与容量影响分配和可行性，净力矩由外力及肢段决定。默认 10 N 时远减近差值范围为 −1.24 至 −0.84 N·m，26 N 样例跨零，排序不稳。这些是示例假设下的范围，不能当置信区间或个体推荐。

## 简化肌肉肌腱路径

参考 [OpenSim Arm26](https://github.com/opensim-org/opensim-models/blob/master/Models/Arm26/arm26.osim) 的屈、伸肌群组织方式，采用六条理想化路径。参数均在 [elbow.py](elbow.py) 的 `PATHS` 并随结果导出。本实现未加载 Arm26 的肌腱参数、包裹体或生理动力学，也未复现其模型输出。

路径长度 `l(q)=l₀−a q−b(1−cos q)`，有符号力臂 `r(q)=−dl/dq=a+b sin q`。求解 `min Σ(Fᵢ/Fmaxᵢ)²`，约束 `Σ rᵢFᵢ=τ` 与 `0≤Fᵢ≤Fmaxᵢ`。最小范数解逐步冻结饱和路径，拮抗肌无额外共同激活约束。残差超过 1e−8 N·m 时 `balanced=false`，隐藏分配结果。无法由净力矩唯一还原个人肌力、协同、疲劳或握力。

## Unity 轨迹、外力及传感器

```sh
python lab.py --out pose-01 trace /path/to/motion.ndjson
python lab.py --out loaded-01 trace /path/to/motion.ndjson --loads /path/to/forces.ndjson
```

[共享包](../../Packages/com.neuralife.upper-limb-core/README.md) 的 [运动帧结构](../../Packages/com.neuralife.upper-limb-core/Runtime/UpperLimbKinematics.cs) 由 [控制器](../../Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/BilateralUpperLimbController.cs) 生成，经 [记录器](../../Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/UpperLimbTraceRecorder.cs) 存盘。同一文件含输入回执、事件与姿态。仅分析 `upper_limb_motion_frame` 的最终输出，忽略其他类型及输入回执中的修补值。文件名不能代替逐帧版本检查。

1. schema 4 从 `finalOutputAngles.elbowFlexionDeg` 转弧度，5 和 6 使用 `finalOutputAnglesRad.elbowFlexionRad`。要求米、标准身体坐标、肘零位版本 1。左为 1、右为 2。身体 +Z 前、+Y 上，对应模型 x、y。保留源、辅助标记、时间及侧别。这里用角度投影到固定姿态，不声称测得原始三维人体位置。
2. 按侧别单独检查时间与 revision。记录器可降采样，因此 revision 允许前跳。段首、epoch 或来源变更、无效或过期姿态、相邻记录间隔超过 100 ms、肩三角任一超过 1°、屈肘速度超过 0.05 rad/s 或加速度超过 0.5 rad/s 等均排除。阈值是工程示例。需要事先确认上臂竖直、手腕中立以及外力已投影。
3. 未提供外力时只输出姿态。明确空载用 `forces: []`，它仍然计算肢段自重。外力 JSONL 每行匹配一条姿态记录，用原始运动文件完整字节的 SHA-256、侧别、epoch、revision 和精确时间戳关联。时钟对齐应在导入前独立完成，不插值。示例单行如下。

```json
{"schema":"elbow-loads/1","motion_sha256":"REPLACE_WITH_FILE_DIGEST","frame":"elbow-forward-up","clock":"unity.timestampS","side":2,"epoch":1,"revision":2,"timestampS":0.04,"origin":"synthetic","force_instrument":"fixture","forces":[{"along_m":0.34,"fx_n":0,"fy_n":-4.903325},{"along_m":0.208,"fx_n":0,"fy_n":10}]}
```

4. `origin` 可为 synthetic、assumed 或 sensor。可选 emg、eeg、glove、reference 子对象均须重复时间、侧别、epoch、revision、clock，标注 instrument 与 quality 为 ok。emg 另需 electrode_site、flexor_rms_uv、extensor_rms_uv。reference 要求 torque_nm、independent 为 true 和独立仪器编号。EEG 与手套仅保留对齐的扩展字段。软件检查声明和时间，设备实际独立性需现场验证。
5. 原始数据与结果仅保留在获批准环境。`results.json` 含源和同步通道，`index.html` 去除了源标识符及通道值，仍可能含动作时序。不可把患者数据加入 Git 或云端任务。测试样例由 [test_motion.py](test_motion.py) 生成。

## 比较简单基线与复杂模型

合成夹具可用 `python holdout.py manifest.json`。脱敏传感器输入使用 [冻结方案入口](Validation.md)，依据原始轨迹和独立外力记录重算。准备多个已对齐的单试次 trace 结果，按匿名对象、侧别、辅助、来源分组。每组至少两条训练和两条留出仅为程序下限。每条记录包含以下字段，在 trials 数组内增加其余试次，split 取 train 或 test，文件路径相对清单。

```json
{"trials":[{"file":"loaded-01/results.json","subject":"fixture-01","side":2,"assisted":false,"origin":"synthetic","date":"2026-10-01","payload_kg":0.5,"split":"train"}]}
```

- 先冻结日期、负载、人员分组、标定参数和误差预算。校准与验证禁用相同日期、负载或运动文件。标签必须来自独立测量。测试参照只在计算误差时使用。
- 使用同一组有完整信号的有效帧，先在单试次内取特征均值，比较角度正余弦、再加外力合量和屈伸肌电 RMS、再加净力矩、最后加六条路径容量占比四种特征。固定岭回归惩罚 0.1，在训练集标准化。按组报告平均绝对误差、逐试次差值和变差试次索引。范围为描述性极值。
- 原有 `paired_model_delta_nm` 为完整模型相对角度、外力和肌电基线的逐试次绝对误差变化。新增 `paired_muscle_delta_nm` 在相同输入上比较 `plus_model` 与 `plus_net_torque`，两者均使用净力矩，前者额外加入六条路径容量占比。负值表示该试次的误差降低。分配结果由力矩及角度推导，改善仅支持这组衍生特征的预测增益，不能据此证明个人肌力估计准确。当前只有合成回归，缺少获批同侧数据和独立仪器证据。

## 验证边界

- MuJoCo 通过独立几何姿态、重力偏置与外力映射比较 6 个角度 × 3 组载荷。力矩、腕位及雅可比的绝对差值要求各小于 1e−8，对应 N·m、m、m/rad。PD 试验从 20° 跟踪到 95°，带重力前馈，要求超调小于 3°、进入并保持 ±1° 小于 1 s、末端误差小于 0.1 mm。轨迹只验证仿真求解。
- 两个指垫使用同一轨迹夹住直径 60 mm、35 g 圆柱，摩擦系数 0.1、0.4、0.8，记录接触、法线、相对滑移与释放。没有力闭合证明。参见 [跨引擎步骤](Unity.md)。
- 真机复测需固定安装包与标定，记录实际段长、支撑点、反力和独立的肘力矩参照。获批后才做同侧 EMG 与姿态同步采集。采集前确定仪器误差上限、有效样本数、时钟偏差预算和跨日验证方案，实测误差与排序翻转超过预定限制时暂停解释。云端只验证公式、代码、合成数据和仿真一致性。

参考 [肌骨模型验证与确认](https://doi.org/10.1115/1.4029304)、[上肢模型研究](https://doi.org/10.1007/s10439-005-3320-7)、[表面肌电解释边界](https://doi.org/10.3389/fphys.2017.00985)、[MuJoCo 约束与接触](https://mujoco.readthedocs.io/en/stable/computation/index.html)。
