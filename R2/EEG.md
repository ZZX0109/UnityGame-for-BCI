# R2 离线实验
在 Tools/EEGHand 运行，Python 3.11+，既有 MNE / SciPy / sklearn 环境，监视器使用 matplotlib。原始信号、受试者记录及模型输出均保存在仓库外。不要接实体设备。

1. python r2_ofner.py <Ofner2017> <output>。S02 MI R01–06 训练，R07–08 选模，R09–10 为已用过的历史回归。按文件 SHA 去重，按轮次切分，提示后 0.5–2.5 s 分类。频带 LDA、慢电位、M1、切空间、分层、FBCSP 与置乱及提示前对照共用切分。以验证集平衡准确率、再以 CLOSE 召回选出 tangent。历史回归 M1 19/36，握合 0/12。tangent 24/36，握合 8/12、张开 7/12、静息 9/12，R09 8/18、R10 16/18。MI 到 ME 张开全部判错。未证明跨会话可用，禁止上线。
2. python r2_finger_transfer.py <ds008446> <transfer.json>。R01 受试者 1–12 训练、13–16 验证、17–20 迁移，18 的 EDF 截断，文件摘要及排除原因写入结果。选中 relative_bands，迁移三人平均平衡准确率 18.22%，同人 R02 为 19.67%。五分类未超过机会水平。附件 PhysioNet 二分类 8/15 与多数基线相同。
3. python r2_intent.py <解压后的Neuralife_R2> <output> <R2Inputs>。设置 NEURALIFE_R2_INPUTS 指向 R2Inputs 后启动 r2/desktop-tasks。CUE 用标签作理想对照，PRED 只用 R09 的预测和输出时间，未校准分数低于 0.60 拒判，100 ms 刷新，2 秒辅助维持。SIM、FAULT 使用附件 32 通道解码夹具，首个窗口静息等待，异常即停。所有来源只映射预设手型，不能产生物权。
4. 在 Synthetic 下运行 python eeg_simulator.py generate --out <dir> --snr-db 10 --channels C3,C4,Cz，运行 python monitor.py，另一个终端执行 python eeg_simulator.py stream --input <dir>/signal.npz。仅本机回环。监视器显示的是默认 10 Hz 合成信号示意规则。丢包、失连及异常时清空窗口，和真实预测分开。python gate_compare.py <gates.json> 对比合成异步窗。种子 10–12 训练，13 校准，14–15 选参数。1.5 秒窗、200 ms 步长、0.8/0.6 门槛、3 次确认。种子 16 正常段全部动作窗握合 43.33%、张开 60%，17 长静息试验无误启动。18 故障窗口无有效动作输出。门控漏检明显，仅用于软件实验。

## 2026-12-19 00:35 · 离线回放来源校验
r2_intent.py 从 Ofner summary.json 读取受试者编号和历史轮次，核对选中模型的试次总数及试次唯一性，保存预测 CSV 的 SHA256。若两个决策落在同一 100 ms 刷新拍、片段超过 Unity 600 s、或 FAULT 没有在复位前真实失效，则拒绝整组输入。先校验全部再写出，输入校验错误不会混用新旧文件。该检查不等于磁盘写入事务。
16 项 Python 回归通过。S02 MI R09 18 次历史决策，重建五任务各四种来源，20 个 CSV 与存档逐字节相同。未更改分类、分组或阈值。不可将历史提示、预测或定时保持视作实时脑电控制。

## 2026-12-19 02:44 · 合成信号及静息延续
- Synthetic/monitor.py 以前可被同一个 1 秒数据包反复填满，在断流时继续显示旧分类。现在拒绝样本重叠、回退序号和逆序时间。eeg_simulator.py 保留文件 session_id，每次播放另生成 playback_id。旧版无播放标识时用 session_id，重播需换会话或重启监视器。发送端测试使用模拟套接字。
- gate_compare.py 新增静息窗口内的动作输出占比和从上一段动作延续的次数。历史合成种子 16 虽然静息段内没有新启动，却有 31/113 个静息决策窗口仍输出动作，11 次从动作段带入。以决策终点标注，不代表实际机械持续时间。
- 冻结原模型和选择过程，用合成校准种子 13 的中位数确定最近 400 ms C3 10 Hz 振幅阈值 6.465 µV。超过阈值只拒判，不生成动作，不覆盖 STOP。另选 19–24 六个种子各自配对，对照 176/678 个静息决策窗有动作，增加拒判后 62/678，静息误启动从 4 次降到 0。两组握合与张开命中率逐种子相同，仍有 11 个方向错误窗。五种故障的 STOP 数量保持不变，坏窗无动作。仅限固定合成频率的离线对照，未改人脑数据模型、Unity 输入或设备。
- Python test_scope 8/8、test_r2_intent 和 test_r2_moving 16/16。运行 python gate_compare.py <output.json>，历史分组和选参保持不变。
