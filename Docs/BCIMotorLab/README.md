# BCI Motor Control Lab · 脑机接口运动控制实验台

本轮在 HandSyncLab 场景中增加一个可退出的实验模式。只驱动右手虚拟模型。原有七个实验入口、Elena 单手历史回放和 R2 结果均保留。所有接触、抬腕、触觉和弯曲响应均为软件仿真，不能用于判断治疗效果。

## 无 Unity 离线入口

```bash
python -m Tools.BCIMotorLab.evaluate --demo --out evaluation.json
```

在已安装测试依赖的环境中运行，输出文件须为新路径。示例从合成 32 通道信号开始，保留原分类器和 0.60 拒判阈值，另外计算阈值对照、独立会话校准与眼动目标预览。目标和眼动 CSV 可逐行核对会话，标签空值可明确结束评价区间。不会向 Unity 或设备发送数据。指标属于合成实验。详见 [本地验证](LOCAL_VALIDATION.md)。真机测试由用户暂缓。

## 五分钟上手

1. 在仓库根目录切到 `r4/bci-motor-control-lab`。用 Unity Hub 和 **2022.3.62f3c1** 打开工程，等待包解析。打开 `Assets/VirtualHand/Experiments/InspireG2/HandSyncLab.unity`，进入 Play。
2. 点击顶部 **BCI 运动控制实验台**，选 **预设指令 → 三手同步 → 开始**。先确认三列响应、停止清空和重播。该路径可在无脑电文件时检查控制流程。
3. 在仓库根目录用 Python 3.12 建立虚拟环境。以下为 Windows PowerShell 示例。先用合成信号看全链路。

```powershell
py -3.12 -m venv .venv
$py = ".\.venv\Scripts\python.exe"
& $py -m pip install -r Tools/BCIMotorLab/requirements-test.txt
New-Item -ItemType Directory -Force BCILocal
& $py -m Tools.BCIMotorLab synthetic BCILocal/demo.motor.jsonl --seconds 20 --scope
```

4. 选 **合成 EEG → 浏览**，选生成的 JSONL，再按 **加载 → 开始**。Player 请粘贴绝对路径。波形顺序为 C3、C4、Cz。分类器尚未积累完整窗口时会显示 `warmup`，具体时长见架构文档。命令行输出使用新文件名，保护先前试次。
5. 点 **导出**，打开系统剪贴板中的目录。每次写入独立的 `frames.csv`、`results.json` 和可离线打开的 `report.html`。路径位于 `Application.persistentDataPath/BCIMotorLab`。导出会暂停离线回放。实时输入需先停止。

## 任务

| 任务 | 操作与判读 |
| --- | --- |
| 意图控制 | 观察 OPEN、CLOSE、REST 与原始分数。HOLD 延续已有闭合，REJECT 撤销闭合。 |
| 三手同步 | 同一时间轴比较控制、弯曲和关节的独立响应。与意图控制共用无负载映射。 |
| 圆柱抓放 | 每列各有一件直径 38 mm、长 100 mm、质量 60 g 的圆柱。观测接触、稳定持有及释放。 |
| 错判与断流 | 自动切到预设，目标为 OPEN。500 ms 注入 CLOSE，1500 ms 拒判，最后心跳 3000 ms，3275 ms 超时锁止。 |
| 辅助对照 | 保持同一来源和文件，先关闭辅助运行到结束，再打开辅助重播完整一轮。第二轮报告显示匹配的成功率和脱手次数。 |
| 眼动融合预览 | 鼠标在中间模型的目标框内驻留 800 ms，等待 CLOSE 决策。只写预览事件，不改变动作。 |

**切换与恢复**　更换输入、任务或辅助会结束当前试次。手动接管进入原连续调节模式。失焦、异常、断流和 STOP 均取消指令。离线暂停可继续，实时暂停即停机。停止后须显式重新开始，新建会话。切换前建议导出要保留的试次。

**数据边界**　Unity 加载标准意图流或原 SDK 双轮包。GDF、EDF、CSV、NPZ 和原始 JSONL 先在本地 Python 转换。默认不输出波形，`--scope` 会在本机意图文件附带三路采样，请仅使用获准数据。不要提交这些文件、参与者信息、模型权重或导出物。合成 32 路和 Ofner 61 路严格隔离。

[架构与协议](ARCHITECTURE.md) · [本地验收与数据准备](LOCAL_VALIDATION.md) · [测试报告](TEST_REPORT.md) · [进度与恢复](PROGRESS.md) · [交接清单](HANDOFF.md)
