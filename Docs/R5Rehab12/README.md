# Neuralife R5　12 项交互原型

[R5.2 运动想象抓放、五指和六轴控制](R52.md) · [逐例比较页生成器](../../Tools/R5Rehab12/IntentCompare/README.md)

[R5.1 独立算法、物理和建模报告](R51.md) · [可编辑模型](RigArt/README.md) · [机械臂视频](Arm3D/M08-Arm3D.mp4)

在仓库根目录用 .NET 8、Python 3.10+ 运行下面的命令。R5 纯逻辑不依赖 Unity Editor。原有测试需安装其既有 Python 依赖。所有命令均可在断开硬件的情况下使用。

```bash
dotnet build Tools/R5Rehab12
dotnet run --no-build --project Tools/R5Rehab12 -- M02 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M08 fault
dotnet run --no-build --project Tools/R5Rehab12 -- M07
python -B Tools/R5Rehab12/cloud_check.py --report ../R5-Replay.html
```

最后一条生成包含 62 个场景的独立 HTML。打开后选模块与条件，点击播放、拖时间轴或逐步检查拒绝原因。每帧是同一 C# 引擎导出的二维投影，HTML 不接收真实设备输入。Unity 菜单为 `Neuralife/R5/Mxx`，打开后点 Play。交互入口和 .NET 工具共用 Core，仿真、独立编译、Editor 与设备验收分层记录。

| 模块与操作 | 核心实现 | 回放数 | 断言数 | 实测与反例 |
|---|---|---:|---:|---|
| [M02 镜像与双侧协同](M02/README.md) | Mirror.cs | 5 | 73 | [报告](M02/TEST_REPORT.md) |
| [M12 观察与运动想象](M12/README.md) | Imagery.cs | 6 | 81 | [报告](M12/TEST_REPORT.md) |
| [M08 双杯选择与共享控制](M08/README.md) | SharedArm.cs | 5 | 81 | [报告](M08/TEST_REPORT.md) |
| [M07 辅助交流板](M07/README.md) | SpeechBoard.cs | 6 | 70 | [报告](M07/TEST_REPORT.md) |
| [M04 左右空间搜索](M04/README.md) | Search.cs | 6 | 74 | [报告](M04/TEST_REPORT.md) |
| [M05 隐藏手与位置再现](M05/README.md) | Matching.cs | 5 | 57 | [报告](M05/TEST_REPORT.md) |
| [M01 坐姿踩踏与步态](M01/README.md) | Pedals.cs | 4 | 55 | [报告](M01/TEST_REPORT.md) |
| [M03 躯干与伸手轨迹](M03/README.md) | Reach.cs | 5 | 44 | [报告](M03/TEST_REPORT.md) |
| [M06 虚拟轮椅路线记忆](M06/README.md) | Navigation.cs | 4 | 90 | [报告](M06/TEST_REPORT.md) |
| [M09 模拟卧室控制](M09/README.md) | Home.cs | 4 | 92 | [报告](M09/TEST_REPORT.md) |
| [M11 虚拟末端迁移](M11/README.md) | TerminalHand.cs | 8 | 64 | [报告](M11/TEST_REPORT.md) |
| [M10 面部动作反馈](M10/README.md) | Face.cs | 4 | 52 | [报告](M10/TEST_REPORT.md) |

[任务清单](STATUS.csv) · [计划](PLAN.md) · [进展](PROGRESS.md) · [云端实跑](TEST_REPORT.md) · [交接](HANDOFF.md) · [本地验收](../../LOCAL_VALIDATION.md)

## 记录约定

匿名 JSONL `rehab/1` 用 session、trial、module、frame 关联。sampleMs 表示当前输入或回放的逻辑时间，processedMs 表示 Unity 内的处理时钟，纯逻辑中为空。时钟未对齐时不可相减。米为输入长度，毫米为误差，角度以度计。valid 标注当前样本，complete 只代表流程走到终点。playback 的回放完成不计主动表现。阅读 outcome、event、reason 以及对应模块的 metrics；未观测量为空值。多个合法结束状态不合并为总分。

## 证据重建

```bash
dotnet run --no-build --project Tools/R5Rehab12 -- test all ../observed
dotnet run --no-build --project Tools/R5Rehab12 -- pairs > ../paired.csv
dotnet run --no-build --project Tools/R5Rehab12 -- paths > ../paths.csv
python Tools/R5Rehab12/summarize.py ../observed
```

正常回归只读固定夹具。更新契约时先对照 Tools/R5Rehab12/Expected 和 Docs/R5Rehab12/Evidence 逐行复核变化。R5 独立字体为项目自带补充字体，源自 Noto Sans CJK SC，附 SIL OFL 许可。需要重新生成时用 `python Tools/R5Rehab12/build_font.py --source /path/to/NotoSansCJK-Regular.ttc --output Assets/VirtualHand/Experiments/R5Rehab12/Resources/Fonts/RehabUiSC.otf`，需 fontTools。
