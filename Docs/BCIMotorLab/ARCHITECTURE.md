# 架构与协议

## 信号链路

```text
本地文件 / 合成器 / Live 只读迭代器
    → sources.Block → checked → Model.check → Decoder.feed
    → neuralife.motor/1 JSONL 或本机 UDP → MotorGate
外部解码器 → external → 同版 JSONL → MotorGate
原双轮包 → SdkHistory.Read → LocalLab.Advance → MotorGate
预设脚本 → MotorGate
    → MotorSession → HandSyncTrial → HandSyncLab → 三路独立模拟反馈
                                     ↓
                          MotorCapture → MotorReport ← 可选评估目标
```

Python 位于 `Tools/BCIMotorLab`，Unity 文件位于 `Assets/VirtualHand/Experiments/InspireG2/Runtime`。原场景不需要重建。没有硬件写出、权限授予或向设备转发的路径。真实来源仅由本地数据提供者声明，协议检查不能独立证明采集真伪。

## 分支和算法

- 分支 SHA 与工程检查见 [PROGRESS](PROGRESS.md)。沿用 SDK04 的 Wire 与 LocalLab。当前包与 sdk04 的 Dist 文件 Git blob 均为 `50a690e29b414cfbb848f9e68ab778b61c429613`。沿用工程中已有的手套读取接口及图片拟合模型。采用 R3A 的 800 ms 驻留与 150 ms 新鲜度规则。未整体合并任何分支。
- `synthetic.py` 选取 `codex/eeg-signal-simulator` 的合成器。32 通道、250 Hz、µV。单独训练 sim32，种子 1000–1011，默认演示种子 42。每 200 ms 提取最近 1 s 的 C3、C4、Cz 在 0.8、10、20 Hz 的复投影幅值，用标准化逻辑回归分类。仅为合成域管线验证。原始模拟事件只用于生成和单独的离线训练。
- `ofner_gdf.py`、`decoder.py` 选用 EEG 分支的 GDF 类别与分窗、ofner.fit/infer、mi_validation 切空间特征和 signal_connector 因果 SOS 状态。保留 M1 六分量 CSP、Ledoit-Wolf 正则、标准化和收缩 LDA。默认 tangent 使用 21 个中央通道，协方差迹归一化、1% 单位阵收缩、训练集对数欧氏均值白化、对称矩阵对数上三角向量化、StandardScaler 和平衡逻辑回归，C=0.1。
- 只在本地对同一受试者 MI R01–06 用事件 1540/1541/1542 训练，训练窗为提示后 [0.5, 2.5) s。检查每轮 18 窗和文件摘要重复。评估路径不取注释、不读关节、手套或未来采样。切窗前对 61 路做共同平均参考和因果四阶 Butterworth 8–30 Hz 带通。推断使用尾随 1024 样本，每 128 样本决策，独立于提示。每一运行重置滤波状态。两种方法均保留原类别和未校准分数，低于 0.60 则 REJECT。离线有提示基线与异步流的数值不可直接类比。
- 资料归属为 P. Ofner、A. Schwarz、J. Pereira、G. R. Müller-Putz (2017)，[BNCI 001-2017](https://doi.org/10.5281/zenodo.834976)，[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。只移植右手 EEG 读取、滤波、分窗和分类代码，未附带数据或权重。

## 数据契约

`Block.data` 为时间 × 通道，`seq` 从 1 开始连续，`first` 为从 0 开始的采样序号。时间由样本位置与 Hz 推导。规范化大小写与空格，拒绝重复和非预期顺序。Ofner 通道名单以 `ofner_gdf.EEG` 为准。没有补通道、重采样或跨域降级。无效标记、非有限样本、整秒平线会触发停机。格式错误中止转换并且不会发布部分文件。

物理量在已知单位的 Ofner 模型内用 V，在显示端用 µV。GDF 物理码 0 和 512 各自保留原数值和独立标签，只允许训练与推断单位匹配。此类模型不能直接接入有物理单位的 Live。EDF 要求明确单位且无混合采样率。场地仍需核对参考电极、接线、极性、放大器及校准。

### neuralife.motor/1

UTF-8，每行或每个本机 UDP 包一个对象。使用 SDK Wire 的 JSON 编解码，独立 schema。外部流最小示例见 [本地验收](LOCAL_VALIDATION.md)。

| 字段 | 约束 |
| --- | --- |
| v, session, side, model | 版本固定，同流会话和模型固定，手侧 right |
| origin | 文件 synthetic、recorded、external，实时 live。内部 history、preset 仅经相应适配器 |
| seq, tMs | 0 开始，连续序号，毫秒严格增加，间隔 ≤250 ms，总时长 ≤600000 ms。起始 REST，终止 STOP |
| command, decision | OPEN、CLOSE、REST、HOLD、REJECT、STOP。decision 标明新的决策，心跳不重复计分 |
| prediction, score, reason, quality | 拒判前类别、可空分数、原因和信号状态。正常 quality 为 ok |
| hz, channels, unit | 原始路径要求匹配模型。合成每 100 ms，Ofner 每 125 ms。分别在 1 s 与 2 s 预热后偶数序号决策 |
| c3, c4, cz, power | 可选最近一段 25 或 64 点和最近 1 s 三路 Hann 单边平均功率谱密度 1–40 Hz。只在本机显示，不进实验报告 |
| sentMs | 仅 live，主机 Unix 毫秒。与新会话 ID、源时钟和 250 ms 超时共同检查 |

文件预检限 32 MiB、24002 行，同一 25 ms 周期内多条动作拒收，STOP 优先。实时接口只接收 127.0.0.1:17540。暂停、断流、手动接管或关闭会撤销未执行动作。会话号用于隔离重启前的数据，不能作为本机恶意进程的认证机制。时钟越界、未知动作、孤立 HOLD、错手、重复、乱序、缺包、信号变化均锁止。主动重播离线文件会生成独立试次 ID。

### 历史路径

原入口仍调用单手早返回逻辑。新入口分开保存 `MotorSession` 和 `Trial.History`，由 SDK 校验同一双轮包，只把命令送到三路映射。旧包缺失 score 时保留空值，重新打包可在完整对账后附加 score 与 prediction。S02 R09/R10 是预先计算的历史预测，100 ms 心跳和 2 s 展示保持均为演示时基。原始 EEG 路径不会利用这条展示时间线。

## 运动、辅助与度量

- 40 Hz 独立步进。Elena 20 路按拇到小指每指四路，滑动至目标约 800 ms。ZRH300 以每指三项屈曲均值乘 0.72，经 R2GloveBench 的一阶响应生成五路弯曲估计。RH5DG2 按名称、轴方向及限位映射到 13 项主动关节弧度，另有 5 项推算从动角。每个模型各自执行接触求解。手套不提供独立对掌。
- 圆柱模式保持原支撑判据，闭合后第 2.0–4.1 s 可请求 80 mm 固定抬腕。仅在该模型已获得支撑后执行。关闭辅助时腕部没有主动路径。开合由意图触发，系统没有从 EEG 解码腕部轨迹。
- 闭合度以四个非拇指 MCP 控制值均值、对应手套弯曲 / 0.72、RH5 对应角度 / 正向上限分别归一化。偏差为三者极差，仅用于比较动作进度。同一指令持续时不重置计时。新动作从源指令毫秒起算，首次顺向变化 ≥0.02 为响应，已响应后闭合 ≥0.90 或张开 ≤0.10 为完成。圆柱闭合按实际 grip 判断。未出现的事件保留空值。派发延迟是仿真时间差，不含脑电采集、解码、传输或硬件延迟。
- 对有目标的决策，OPEN/CLOSE 与目标不同记一次错误触发。REJECT 按决策计。目标来自预设或独立评估文件，不能参与控制。无目标时错误触发数为空。
- 每个新的圆柱闭合请求计一次尝试。获得稳定 grip，随后主动释放并回到张开区间，期间几何有效、无掉落且未遭拒判才计成功。中断的未完成请求保留在分母。无尝试时成功率为空。脱手按 dropped 上升沿计。穿模深度取约束及积分后代理间隙负值的最大幅度，单位 mm。该数值不说明渲染三角网格或人体组织实际受力。
- `frames.csv` 每 tick 三行，`results.json` 每 tick 一个对象，含三条独立 lane，停止状态无执行向量。报告独立记录虚拟反馈和空的硬件字段。未给出量不插值。HTML 不依赖外部脚本。

## 离线决策评价

输入块 → 原分类器 → neuralife.motor/1 决策流 → 时钟与来源检查 → 单独的阈值、置信度和眼动分析。无发布路径。模型仍分别要求 32 路 250 Hz 合成域或 61 路 512 Hz 记录域。无效采样或平坦通道的 STOP 清空上一预测和分数。外部流检查序号和分数类型、模型名、信号参数连续性及同一 25 ms 执行周期内重复的非停止指令。

评价只取独立 decision，去掉被同一执行周期 STOP 覆盖的决策。阈值表覆盖 0.50 至 0.90。coverage 的分母为全部独立决策，accuracy_accepted 的分母为存在参考且被接受的决策，correct_fraction 以所有已对齐决策为分母。混淆矩阵按参考类别分行，列为预测类别及 REJECT。以分数每 0.1 分箱，ECE 为样本数加权的置信度和实际正确比例的绝对差。Brier 分数只衡量最高分类是否正确，未重建完整类别概率。缺失参考或无合适分母时保留 null。预览只消费当前及过去的凝视采样，尚未测量真实眼动或设备延迟。

标签采用左闭右开的有效区间，空值标记未标注区间。所有独立决策仍参与接受率和预览，只有在有效区间内的决策参与混淆矩阵及校准。`label_coverage` 为已对齐数除以独立决策数，分母为零时返回 null。`unlabelled_count` 统计无标签的独立决策。校准至少需要 20 个有标签的决策、两种正确性结果、不同分数和单独评价集。重复片段筛查采用相同长度的滑窗，对比类别与原始分数，忽略时间平移。此规则仅用于排查重复使用数据，可能拒绝恰好完全相同的独立输出。
