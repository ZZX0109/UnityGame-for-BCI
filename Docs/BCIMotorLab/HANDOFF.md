# 研发交接

2026-12-27 起可按 [本地验证](LOCAL_VALIDATION.md) 单独运行离线评价，原始类分数和阈值未替换。真机全部暂缓。会话隔离、未标注区间及截短重放已纳入离线回归。异常结束、重复 JSON 字段和心跳估计一致性已加入离线回归。已核对 250 Hz 和 512 Hz 的短块及断流，修复 512 Hz 奇数块后半毫秒误判。离线评价也校验可选波形和功率谱。时限与异常同现时，无效采样先于恒值通道，两者均先于正常到期。末块跨分片时，解码器在流结束处检查最后一秒，Python 与 C# 已对齐短块停止时钟。恢复时复跑本地验证中的末块、时限专项和 SDK 文件回放。已确认最后一个 JSONL 分片的时钟或结构错误先于该片内的信号失效。合法片内的首个无效点则先于下一片错误。用 test_fragment_faults.py 复核。CSV 已按解码步或首个异常点交出数据。CSV 和 JSONL 在停止后的坏行不会改写停止原因。用 test_csv_boundaries.py 复查。已复核原始幅度和功率谱的协议范围。恢复时复跑 test_numeric_limits.py，独立 C# 应看到 14 组分片回放。已核对原始 JSONL 在缺测点前后出现布尔值、带引号数值及超长整数时的拒绝顺序。已复查有效性向量类型、未知标记与遮蔽电极的优先级，按 test_array_validity.py 复跑。已补齐相邻片与流起点双重时钟检查，按 test_live_clock.py 复跑。已核实分片首末点及发送前 250 ms 边界。恢复时用 test_live_freshness.py 复核决策、心跳与 STOP。已核实单片多步的独立时限、时钟倒退和断流后拒绝补包，按 test_live_bursts.py 和独立 C# 的 LiveBurst 复跑。已复查批量发布时的过期决策和后续分片错误，并校验了排队时收到的 STOP。恢复时核对 26 组回环测试与来源时钟。下一步检查多条排队心跳和首次 REST 同批终止的边界。Unity 与真机继续按用户要求暂缓。


收到停止或入口错误时，接收端先核对排队心跳，保留最早能验证的异常。多心跳、首次 REST 和停止同批的本机回环已复测。恢复时按 [本地验证](LOCAL_VALIDATION.md) 核对 165 组、26 组、216 组时限组合与 10 组 UTC 复测。先校验收到的心跳，再做积压与断流检查。派发延迟只属于新决策。下一步核对时钟回退与手动停止同一步时，界面数据源与导出终止帧是否一致。

开发分支为 `r4/bci-motor-control-lab`，拟审查目标为 `r3/b-hands-1710`。Git 基线 `715605452859f6e0b42edceff029552aadd85297`。交付限独立分支，未创建 PR、未合并、未改动 main 或 Game01–03。

## 建议的 PR 标题与内容

**在 HandSyncLab 接入可验证的 EEG 意图管线、三手控制与实验报告**

- 复用 Ofner 因果预处理、切空间与 M1 基线，隔离 32 路合成模型、61 路历史信号、只读实时源和外部解码。协议使用 `neuralife.motor/1`。
- 新增中文 BCI 面板。原历史入口保留 Elena 单手行为，另可在三手模式选择 R09 或 R10。SDK 仅处理本地数据。动态建模沿用原有仿真与运动限位。
- 加入圆柱抓放、注入错判与断流、固定抬腕辅助对照、鼠标代替眼动的预览及 CSV、JSON、HTML。额外的历史分数在校验后写入新包。
- 验证入口与限制详见 [TEST_REPORT](TEST_REPORT.md)。本地 Editor 和真实设备尚未验收。

## 评审顺序

1. 对照 [ARCHITECTURE](ARCHITECTURE.md) 检查 `sources.py`、`decoder.py`、`protocol.py`，确认无跨域补齐、标注输入或未来采样。
2. 查看 MotorGate、MotorSession、SdkHistory、HandSyncTrial、HandSyncLab 的停止路径。原始历史早返回和三手路径应能分别运行。
3. 复查 MotorCapture、MotorReport 的计时、代理几何、误触发分母和空值。按 [本地步骤](LOCAL_VALIDATION.md) 生成两轮辅助对照及一轮故障报告。
4. 检查大写 `Docs/BCIMotorLab` 与项目原有小写 `docs` 在大小写不敏感的工作站上的显示。只提交本目录的文件。

## 尚未完成的现场验收

- [ ] 指定 Editor 的完整编译、EditMode、PlayMode、Windows Player、中文字体与不同分辨率下的面板。对照原有历史结果、几何接触、释放及低帧率行为。
- [ ] 经授权的 R09/R10 双轮包和真实 Ofner 记录，核对去重、通道、电极参考、单位、设备时钟、真实信号质量、受试者与数据分组。评估误触发和拒判，不得从合成结果外推。
- [ ] EEG 场地只读适配器，检查单调时钟映射、积压、接收延迟、掉线、重连、新会话及丢包恢复。独立验证采集到动作的端到端延迟。
- [ ] ZRH300 压力、五指传感器和执行反馈的独立性，RH5DG2 通道方向、关节量程、触觉映射、实测回读和手侧。当前工程没有这些设备的执行接口。
- [ ] 眼动设备坐标标定、视线有效性、目标关联、时间同步以及失焦撤销。当前只有鼠标测试入口。
- [ ] 现场伦理授权、隐私、数据存储与安全审查。若未来有实机项目，需在独立受控环境另行完成硬件联锁、急停和操作者安全验收。本分支始终限虚拟仿真。

## 复核与恢复

```bash
git fetch origin r4/bci-motor-control-lab
git switch r4/bci-motor-control-lab
git rev-parse HEAD
git log --oneline 71560545..HEAD
git diff --check 71560545..HEAD
git diff --stat 71560545..HEAD
```

本轮各阶段的恢复点见 [PROGRESS](PROGRESS.md)。若要在原行为下对照，可直接点“返回三模型实验台”，也可用独立工作树打开基线。保留本地 Replays、BCILocal 和 persistentDataPath 结果，避免随 PR 发送。
