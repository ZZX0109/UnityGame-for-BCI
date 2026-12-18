# RH5DG2 关节与意图仿真

从 r2/eeg-intent 的 r2_intent.py 生成输入。在 Unity 编辑器启动前设置 NEURALIFE_R2_REPLAY 为所选 CSV 全路径，打开 Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity，选择手动、空载。重新选手动重启回放，失焦或暂停后停机。清除变量并重启恢复手调。实时预览中间为真实 G2 模拟器，左上为同意图的 Elena 预设，左下为五个手套模拟弯曲百分比。拇食指捏合与手套五指握合是各自的预设响应。物体、自由操作、PICO 跟踪等模式不授予 EEG 控制。回放不声称产生真实抓握。

G2Model 顺序为小、无名、中 MCP、中侧摆、食 MCP、食侧摆、小到食四路 PIP、拇侧摆、拇 MCP、拇 DIP。对应 Elena 屈曲控制从小到食的基址 16、12、8、4，三节内按 MCP/PIP/DIP 再加 0/1/2，张合加 3。拇指采用独立预设。G2 每指一个从动节点，按 Link.Read 计算。四指约 1.12 × PIP，拇指约 1.09 × MCP，保留各节点配置偏置。此处的零位与符号属于仿真弧度模型，不能与厂商表 40 的绝对角度直接互换。

附件把来源写成 SYNTHETIC_R2 会令 Retarget.Map 按空间关节解析。现保留 MANUAL 的 13 角向量，intentSource、intentCommand 独立记录。Session 的 target、feedback、glove.requested、simulatedInput、simulatedBend 分开，手套沿用附件一阶模型的 0.4 s 参数，端点可逐指设定，丢帧、异常通道或中断时锁存。仅软件反馈。未发送设备指令。

Unity 2022.3.62f3c1 初测 rBaseEdit 46/46、rBasePlay 3/3，新增同步演示 rTwinPlay 6/6。检查小窗后修复只看见腕部的问题。最终 rSyncEdit 16/16、rSyncPlay 2/2。不同轮存在共同测试，不求和。
MatchedVirtualBench 用 NEURALIFE_R2_INPUTS 和 NEURALIFE_R2_SCREEN 指定输入及输出目录，逐 25 ms 用同一意图运行 Session，未经实体设备。20 份输入均进入模拟并按时间终止。五项任务复用各自来源的同一序列，不是 20 个独立试验。以 PourMilk 为例，平均绝对误差先按通道再平均。

|来源|停止前步数|请求抓握步数|RH5 仿真 °|手套仿真 0–1|
|---|---:|---:|---:|---:|
|SIM|720|408|0.297|0.0263|
|FAULT|328|216|0.326|0.0237|
|CUE|10680|480|0.120|0.0106|
|PRED|10680|720|0.180|0.0159|

静息步占比较大。精度不能外推到硬件，CUE 是已知提示。FAULT 在 8.2 秒停止，停止后不把缺测写成零误差。

## 2026-12-18 22:39 · 同一时钟的离线读回

Tools/R2/feedback.py 从套件迁入离线解析与审计，去掉总线访问。RH5 仅支持候选的 13 路表 40 绝对角度，手套仅支持拇到小指 5 路归一化弯曲量。仅在已核对单位和时钟且存在独立反馈时导入。输入文件按行 JSON，每次只放一个设备和一次记录。命令示例 `python Tools/R2/feedback.py <记录文件> --device glove --kind FIXTURE`。来源还可选 CANDIDATE 或 MEASURED，脚本不验证自报来源的真实性。

沿用附件的 seq、rx、target_t、target、measured 和 unit。目标时间必须不倒退，同一时刻保持原目标合法。拒绝同刻异值、仅有目标时间、故障 ACK 和跨手混合。序号和采样率只统计反馈行。默认 150 ms 为离线配对上限，超时不授权任何动作。无目标时只报告流质量。complete_comparison 表示配对完备，hardware_authorized 恒为 false。模拟弧度和同源复制目标不能替代实测。

在 Tools/R2 执行 python -B -m unittest test_feedback，7/7 通过。附件 glove.jsonl 仅为夹具，3 帧、1 条 ACK、20 Hz，绝对误差 P95 0.4，目标年龄 P95 56 ms。无设备访问、无机械延迟结论。证据 R2-evidence/feedback-side-test.log 和 feedback-side.json。

## 2026-12-19 00:35 · 最后一帧之后的断流
Tools/R2/feedback.py 现在把带时间的 ACK 当作录制仍在继续的证据，仅测量帧更新反馈时钟。文件审计可以传入同一时基的 --end-rx 秒数。结束时间未知时只检查到最后一个带时间的事件，不能推断之后设备在线。observed_tail_ms 为可见尾段时长。末尾断流、事件时钟回退、终点早于末条记录均不通过。9 项 Python 测试通过。夹具末帧 0.16 s，合成终点 0.31 s 通过，0.311 s 返回 2。ACK 延续至 1 s 也会拒绝。没有连接总线、触发执行器或取得真实设备性能数据。

## 2026-12-19 02:44 · 分通道核对目标变化
Tools/R2/feedback.py 检出没有 hand_id 却自报 MEASURED 的 RH5 文件，避免把身份不明的两帧当成完整的手部对比。输入仍须外部核对来源，脚本不会授权设备。候选数据与离线夹具继续分开。
在无异常且逐帧配对完整时，changed_target_samples 与 changed_target_mae 仅统计相邻参考向量发生变化的通道。未变化的通道返回 null，不把长时间保持或其余静止指计为零误差。不完整的时间序列不跨空洞做差。此值描述变化当帧的偏差，不能当作稳态误差或机械响应延迟。
test_feedback 11/11。附件手套夹具每指只有 1 个变化样本，五指偏差 0.3、0.4、0.4、0.4、0.4。无硬件读写。

## 2026-12-19 04:48 · 目标变化后读数未动

Tools/R2/feedback.py 在无断行、时钟错误且每个样本均已配对时，逐通道报告最长连续等值段。首次目标变化而反馈不变时开始计时，反馈变化即结束，只用读数时间差，ACK 不延长区间。量化、响应延迟和传感器异常都可能产生这种现象，不能直接认定卡死。该统计与数据完整性分开，不能授权实机。

test_feedback 13/13。feedback-0448.ndjson → feedback-0448.json 为五通道 FIXTURE，第二通道目标连续变化 2 次，读回不变，序号 1–2 共 50 ms，第四通道随动，尾部 ACK 没有延长区间。无真实设备采集。下一步用显式量化分辨率区分微小抖动与有效变化，待厂家参数到位后才评定硬件。
