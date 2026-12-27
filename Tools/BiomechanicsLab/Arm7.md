# 七自由度上肢实验与三维回放

要检验前臂支撑如何改变肩、肘和腕的负担，可先固定动作、几何和手端载荷，只改变支撑力。工具对同一帧计算无支撑和给定支撑下的七个净力矩。手端保持同一轨迹时，前臂支撑会改变肩、肘负载，腕部力矩应保持不变。这是一条可以直接在回放中检查的结果。

## 快速上手

在本目录用 Python 3.12 运行，依赖装在项目外的独立虚拟环境。七自由度计算使用 NumPy，跨引擎检查另需 MuJoCo。每条命令使用新目录。

```sh
python -m pip install -r requirements-physics.txt
python -B -m unittest -v
python arm_lab.py --out right-demo --physics
python arm_lab.py --out left-demo --left
python arm_lab.py --out known-target --preview --physics
```

离线打开 `index.html`，拖动画面旋转，用关节表切换曲线并查看正负两个驱动群。每次运行会保存完整的 `results.json`。开启 `--physics` 时还会写出对应的 `arm7.xml`。文件均限本地受控环境，输出包含动作轨迹及衍生信号，不上传可识别记录。

内置示例在 4 秒内伸手、停留和返回，共 201 个合成采样点。手端刚性点载荷 0.5 kg，前臂支撑力随动作在 3 至 7 N 间变化。默认模式使用截至当前样本的信息。下表为默认参数和右侧示例的离线复算。

| 计算条件 | 7 轴同时满足残差限值的帧数 | 七轴全部帧均方根残差 |
|---|---:|---:|
| 当前帧负载分配，保留激活延迟 | 44 / 201 | 0.06481 N·m |
| 已知下一帧目标，提前计算激励 | 201 / 201 | 小于 10⁻¹² N·m |

`--preview` 只接受内置合成轨迹，禁止和 `--trial` 一起使用。它先用当前激活计算下一步的疲劳和每条路径可达的激活上下界，再对下一帧已知的净力矩和肌肉容量求解目标激活，最后反算当前激励。发生饱和时保留残差。该对照在同一个数学模型内完成正解与逆解，用途是检查时延及边界，无法据此推断真实肌肉预测精度或实时控制效果。

## 模型、变量和验证

1. **运动学**　肩固定在原点，取身体前方、上方、右方为 X、Y、Z。左右侧编号依次为 1、2。输入通道顺序固定为肩屈曲、肩外展、肩轴旋、肘屈曲、前臂旋前、腕屈曲、腕偏斜。角度单位 rad。关节旋转依照 [实验室默认几何与 ForwardUnchecked](../../Packages/com.neuralife.upper-limb-core/Runtime/UpperLimbKinematics.cs)，按肩外展、屈曲、轴旋，再肘屈、旋前、腕屈、腕偏斜相乘。Unity 到本模型的位置映射为 (Z,Y,X)，旋转轴还需换符号。局部逆解 `solve_position` 采用限位阻尼最小二乘，以手端误差小于 0.01 mm 为收敛判据。`ik` 输出对中间帧手端的求解示例。冗余解只匹配位置，奇异或限位时可返回 `converged=false`。
2. **力学**　[arm_chain.py](arm_chain.py) 递推各节段的角速度、角加速度、质心及远端加速度。每段取轴对称等效圆柱惯量，将质心力 `m(a−g)` 和转动惯性矩 `Iα + ω×(Iω)` 投影到所有近端关节。手端点质量随手加速。重力为 9.80665 m/s²，支撑沿世界 Y 正方向，受力点在前臂。以无支撑需求 T、向上每牛顿对应的力臂向量 h 表示需求 `required_nm = T − h F`。`design_support_n` 为同姿态、同加速度下令七轴净力矩平方和最小的静态设计对照量 `clip(h·T / (h·h), 0, support_cap_n)`。力臂接近零时取 0。该量没有考虑舒适度、局部压强、额外躯干运动或安全边界，严禁作为设备设定。
3. **肌肉模型**　[muscle_drive.py](muscle_drive.py) 使用 14 条理想化单关节拮抗路径，每轴各一正一负。恒定有符号力臂 r，纤维长度 `l = l₀ − r(q−q中)`，正向伸长速度 `v = −r q̇/(10 l₀)`。缩短时速度因子为 `max(0, 1+v)/(1−4v)`，拉长时为 `1+0.4v/(0.1+v)`。总力为 `F₀[a(1−f) exp(−((l/l₀−1)/0.45)²) fv + 0.15 (max(0,l/l₀−1)/0.3)²]`。系数为合成参数。模型简化为刚性肌腱、零羽状角，不含肌腱顺应性、跨关节肌肉和韧带。回放中的线条只标识驱动群，不表达真实附着点。
4. **激活和疲劳**　扣除被动力矩后，由对应方向驱动承担余量并在容量上限处截断。首帧假设预持、未疲劳，初始激活等于首帧激励。后续按上一帧激励 u 递推 `ȧ=(u−a)/τ`，上升和下降时间常数分别为 30、60 ms。模型疲劳状态 `ḟ=k_f a (1−f) − k_r (1−a)f`。每段以段首激活计算疲劳，用指数解积分。`feasible` 表示当帧忽略激活滞后和 EMG 混合时，有界容量能覆盖需求。`balanced` 表示用实际模型激活计算后的每轴绝对力矩残差均不超过 0.05 N·m。超限保留残差，肌力分配不足以重建动作。此工程阈值没有临床含义。
5. **交叉核查**　[arm_reference.py](arm_reference.py) 按相同参数、轴和坐标独立生成 MuJoCo 刚体树。逐帧比较关节点、支撑点和逆动力学力矩，分别要求误差不超过 10⁻⁸ m、10⁻⁸ m 和 10⁻⁸ N·m。数值一致只能验证这套刚体方程的实现。该步骤不检查肌肉参数或真实人体几何。自动化还覆盖已知静载、左右镜像、雅可比差分、128 组固定种子随机动态姿态、过载与篡改反例。

## 输入自己的工程参数

保存为 `profile.json` 并运行 `python arm_lab.py --profile profile.json --out config-01 --physics`。可只改需要的字段。前三段依次为上臂、前臂、手，质心比例从近端算起。半径用于估算惯量。七个强度比例按上述通道顺序同时缩放该轴两侧驱动，不能用作个体肌力证据。

```json
{
  "lengths_m": [0.30, 0.27, 0.16],
  "masses_kg": [1.9, 1.1, 0.4],
  "radii_m": [0.045, 0.035, 0.032],
  "com_fraction": [0.45, 0.43, 0.5],
  "strength_scale": [1,1,1,1,1,1,1],
  "support_fraction": 0.8,
  "support_cap_n": 12,
  "fatigue_per_s": 0.08,
  "recovery_per_s": 0.025
}
```

## 载荷、角度和 EMG

将下列合成样例保存为 `trial.json`，执行 `python arm_lab.py --trial trial.json --out emg-01 --physics`。外部记录使用 `origin=recording`，真实来源、标定与授权在本地另行保管。只允许已经同步的一段同侧连续轨迹，载荷质量恒定，姿态角、角速度、角加速度分别用 rad、rad/s、rad/s²。时间严格递增，间隔最多 100 ms。未知载荷不能填零。外部数据的滤波、时钟对齐、坐标系和导数一致性需先独立检查。

```json
{
  "schema": "arm7-trial/1", "origin": "synthetic", "side": 2, "payload_kg": 0.5,
  "calibration": {"rest_uv":[10,10],"reference_uv":[110,110],"weight":0.3,"side":2,"electrode_site":"fixture"},
  "frames":[
    {"t_s":0, "q_rad":[0,0,0,1.57,0,0,0], "dq_rad_s":[0,0,0,0,0,0,0], "ddq_rad_s2":[0,0,0,0,0,0,0],
     "support_n":5, "emg":{"side":2,"t_s":0,"quality":"ok","electrode_site":"fixture","rms_uv":[35,12]}},
    {"t_s":0.02, "q_rad":[0,0,0,1.57,0,0,0], "dq_rad_s":[0,0,0,0,0,0,0], "ddq_rad_s2":[0,0,0,0,0,0,0],
     "support_n":5, "emg":{"side":2,"t_s":0.02,"quality":"ok","electrode_site":"fixture","rms_uv":[45,12]}}
  ]
}
```

- EMG 可整段省略，此时也移除 `calibration`。提供时，每帧都必须带有与标定侧别和电极位置相符、质量标记为 ok、时间完全相同的 EMG。两列始终为同侧肘屈、伸肌群。可将 `rms_uv` 换为 `window_uv` 与 `sample_hz`，窗口为截止该帧的 20 至 250 ms 已滤波双通道微伏样本，采样率 200 至 10,000 Hz。工具对各列移除直流均值后取 RMS，不做原始信号滤波。
- 每列按 `clip((RMS−rest)/(reference−rest),0,1)` 归一化，越界标记 `emg_clipped`。以 `weight` 为 EMG 权重与模型激励线性混合，仅影响肘部两组驱动。肌电和力矩的关系需要现场独立标定。不能据此判断个人疲劳、诊断病情或调节设备。

## 对齐 Unity

`python arm_lab.py --trial aligned.json --unity motion.ndjson --profile profile.json --out unity-01 --physics`

1. 在上面的 trial 根对象追加 `motion_sha256`（原 NDJSON 完整字节摘要）、`clock` 为 `unity.timestampS` 和 `geometry` 为 `fixed-base-lab-axes`。删除各帧的 q、dq、ddq 三个数组，改为与选定侧别完全一致的 `epoch`、`revision`，`t_s` 对应 `timestampS`。保留各帧的已知支撑和可选 EMG。
2. 只处理 schema 5 或 6 的 `upper_limb_motion_frame`，使用最终角度和记录器输出的角速度、角加速度。要求躯干固定、肩原点相对身体位移不超过 1 mm、锁骨零位、不含腕预测、姿态有效、无过期标志，且运动学参考肩到肘、肩到腕向量与模型误差均不超过 1 mm。当前含腕预测的 v6 帧会被拒绝。真实设备的轴标定、肩基座静止和坐标转换仍需核实。来源、辅助状态或 epoch 变化时先分段。不同文件必须重新计算摘要。
3. 工具不会执行 Unity 或读取外设。云端输入检查使用合成记录。公司内复验时需同时保留独立参考仪器力矩、实际载荷位置与方向、支撑点反力和同步同侧 EMG 的证据。固定训练/留出划分、误差预算和排除标准，先复查时间、几何与过载。旧版单肘工作台的 [留出试次比较](README.md#比较简单基线与复杂模型) 已加净力矩匹配基线，与七自由度演示分开报告。

### 参考资料

- [MuJoCo · 计算与逆动力学](https://mujoco.readthedocs.io/en/stable/computation/index.html)
- [Millard 等 · Hill 型肌肉模型与数值方法](https://doi.org/10.1115/1.4023390)
- [Hicks 等 · 肌骨仿真验证和确认](https://doi.org/10.1115/1.4029304)
- [Vigotsky 等 · 表面肌电幅值的解释范围](https://doi.org/10.3389/fphys.2017.00985)

上述资料供建模和验证方法参考。当前的几何、强度、曲线与疲劳系数是工程假设，未采用论文中的个体数据。
