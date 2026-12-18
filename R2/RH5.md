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
