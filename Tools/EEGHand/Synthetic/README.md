# Neuralife 脑电信号模拟器

这是一个面向 Unity 接入、数据回放和算法管线测试的合成脑电源。它生成 32 通道、固定采样率的微伏信号，包含静息、右手张开、右手握合三种状态，以及运动区节律变化、50/60 Hz 工频、眼电、肌电、慢漂移和可控丢包。

所有输出都明确标为 `synthetic=true`。它不能替代真人脑电，不能用于证明分类算法有效，也不能产生临床结论。

## 快速开始

```powershell
python -m pip install -r requirements.txt
python eeg_simulator.py generate --out Demo --duration 60 --seed 42 --csv
python -m unittest -v test_eeg_simulator.py
```

生成目录包括：

| 文件 | 用途 |
| --- | --- |
| `signal.npz` | 原始 32 通道模拟脑电和有效采样掩码 |
| `signal.csv` | 使用 `--csv` 时生成，便于人工检查 |
| `events.jsonl` | 单独保存的合成真值，只用于评分和对齐 |
| `oracle_predictions.jsonl` | 测试专用 Unity 指令，不是算法预测 |
| `metadata.json` | 参数、质量信息、文件哈希和适用边界 |

`oracle_predictions.jsonl` 使用现有 Game04 EEG 离线回放的 version 1 格式。将它复制到项目的 `Assets/StreamingAssets/Replays/eeg/`，在 `PhysicalGraspLab` 的“EEG · 右手离线回放”中选择、加载和播放。`left` 表示返回张手姿态，`right` 表示握合，`rest` 表示初始姿态。界面、报告和演示必须继续注明这是 Oracle 合成测试指令。

## UDP 实时流

```powershell
python eeg_simulator.py stream --input Demo/signal.npz --host 127.0.0.1 --port 9001 --speed 1
```

默认每 100 ms 发送一个 JSON UDP 包。包中只有原始信号、有效位和时钟，不包含动作标签：

```json
{
  "schema": "neuralife.synthetic-eeg/1.0.0",
  "synthetic": true,
  "session_id": "synthetic-example",
  "sequence": 0,
  "first_sample": 0,
  "sample_rate_hz": 250,
  "channel_names": ["Fp1", "Fp2"],
  "valid": [1, 1],
  "values_uv": [[0.12, -0.03], [0.18, -0.01]]
}
```

Unity 或算法接收端必须用 `session_id + sequence + first_sample` 检查重复、乱序和缺包。无效采样在 UDP 中以 `0` 传输，同时 `valid` 为 `0`，不能把它解释为真实零电位。

## 推荐验收

1. 同一 seed 重复生成，`signal.npz` 内容完全一致。
2. UDP 接收端能检测重复、丢包、乱序和采样率改变。
3. 暂停、恢复和重连后时间轴不倒退。
4. 原始信号流中没有 `OPEN`、`CLOSE` 或事件标签。
5. Oracle 文件只验证 Unity 控制通路，算法评测只读取 `signal.npz`，评分时才单独读取 `events.jsonl`。
6. 测试报告分别写明合成管线、公开真实数据和实体设备数据，不能混合统计。

## 下一步接入现有仓库

建议放入 `Tools/EEGHand/Synthetic/`，测试放入 `Tools/EEGHand/tests/`。先作为独立工具接入 `feat/eeg-hand-replay`，不要修改真实数据脚本的默认入口。后续增加一个 `IEegSampleSource`，让文件、UDP、真实采集设备使用相同数据帧，同时保留不同的来源标记和日志目录。
