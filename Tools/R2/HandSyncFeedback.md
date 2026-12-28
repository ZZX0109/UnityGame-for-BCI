# HS03 离线反馈回放

仅使用合成夹具。运行时不读取总线、真实日志或 SDK，设备输出与授权保持关闭。Unity 模型响应单独记录，不能用于评定实体跟踪精度。

## 复算

在项目根目录使用现有的 Python 3.11+ 与 NumPy。本机复验使用 PsychoPy 自带的 Python 3.11 和 NumPy 2.4.6。

```powershell
$py = 'C:\Program Files\PsychoPy\python.exe'
& $py -B -m unittest discover -s Tools/R2 -p 'test*feedback.py'
& $py -B Tools/R2/hand_sync_feedback.py --build (git rev-parse HEAD)
```

默认写到 `BuildOutput/HandSync/feedback`，可用 `--out` 指定新目录。输出不进入个人数据目录。

- `replay.ndjson` 逐行保存模拟时钟、构建、会话、试次、手侧、质量、单位与分列数据。按 session、trial、device 分组并保留文件顺序。seq 为意图步号，feedback_seq 单独用于回读连续性检查。rx 为合成主机接收秒数。
- `channels.csv` 提供各通道的命令、ACK、发送回显、估计和独立编写的夹具响应。measured 始终留空。按试次、设备、通道分别绘制，只有两列时钟同源时才对齐目标和响应。
- `summary.json` 区分测试判定 test 与实际检测结果 observed。故障被预期拒绝也属于测试通过。完整、同钟的合成序列可以报告相对预设的逐通道差异。硬件精度、端到端延迟、压力和未标定的设备映射为 null。observed 的数字键从 0 开始，表中 slot 从 1 开始。

## 统一工程的复核入口

在工程根目录运行以下命令。前两项使用临时合成数据。最后一项显示离线 HS03 记录分析工具用法。实际生成报告时应指定新的输出目录。

```powershell
& $py -B -m unittest discover -s Tools/R2
& $py -B -m unittest discover -s Tools/Glove
& $py -B Tools/R2/hand_sync_report.py --help
```

圆柱记录中途切换输入来源或辅助方式会使该试次无效。多种来源和辅助方式并存时，汇总保留尝试与完成数，混合完成率留空。详见生成目录的 `summary.json` 内 `cylinder_by_condition`。模型成绩均不代表使用者的自主动作。

历史回放只使用具备来源和逐步回执的历史实验目录。在项目根目录执行 `python -B Tools/R2/stage_sdk_history.py VERIFIED_ROOT NEW_REPLAYS`。源目录下要求同时具备 run9 与 run10，目标目录不得已存在。两轮校验、写入和复读都通过后才发布整套结果。合成夹具的 `test_only` 标志全程保留，不能用于正式回放。Unity 的离线批处理入口为 `Neuralife.VirtualHand.Editor.EegPredBatch.Run`，由现有 `Tools/EEGHand/r2_loopback.ps1` 调用。仅用于本地实验，回执不代表动作执行、计分或设备反馈。

## 原分支的复现结果与判据

在 `29f4d3bc` 上先运行原有 18 项测试，全部通过。三帧正常对照中参考弯曲量为 0.5，读回依次为 0.3、0.4、0.5，每指 MAE 为 0.1 bend01。旧 JSON 路径即使显式标记发送回显、非独立读回或不同时钟，仍给出完整比较。修订版保留正常值，三种反例拒绝比较。CANDIDATE 和部分无效的序列也不再报告误差，避免对残留样本评分。原有无时钟名称的 FIXTURE 仍遵循其约定的单个会话时钟。MEASURED 配对现要求明确声明 independent=true、同名的 clock 与 target_clock，RH5 还需要 hand_id。自报字段不构成设备授权或真实性证明。

两个设备各有 12 个试次，RH5 另有两个分区反例。每个试次 8 个步长 25 ms 的输入，目标在第 3 帧从量程的 25% 切换至 60%。合成接收偏移固定为 10 ms。沿用 150 ms 过期上限，夹具分辨带为 0。仅在已知阶跃输入下，以首个非零变化的方向、越过目标及持续 125 ms 不变分别识别反向、超调和持平。后者只描述本夹具的冻结注入。正常量化或滞后的设备也可能出现持平。

- PASS · 23 项 Python 测试，26 项回放检查。其中两组正常，6 个有方向或持平异常的通道均定位到 RH5 食指 MCP 或手套食指。其余 18 组按预期拒绝，覆盖丢包、错手、重复、过期、异钟、仅回显、仅估计、仅 ACK 和分区错误。
- FAIL · 本轮以上复验无失败项。
- BLOCKED · 未获得正式接口、授权与独立回读。须确认 RH5 表 40 的关节方向、角度零位、绝对角限位、手侧和八区线序，以及手套传感器输出、压力单位与时钟。未标定时禁止将表 40 绝对度数直接换算成关节弧度。
- NOT RUN · 真实设备读取、实体控制与人体试验。

模型核对沿用 `G2Model.json` 的 13 主动关节名、配置序号及弧度范围，与 `feedback.LIMITS` 的表 40 候选绝对角范围并列。按 `Mechanism.FK.Set`，八区为拇、食、中、环、小和模型局部 Y 坐标 +23、0、−23 mm 的三个掌面代理。缺测要求 valid=false 且 level01 为空。软件分区没有实际传感器标定含义。来源见 [InspireG2/Sources.md](../InspireG2/Sources.md)。
