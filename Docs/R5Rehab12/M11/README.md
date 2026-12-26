# M11　虚拟末端迁移

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M11`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M11`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

依次选人体手、仿生手或夹爪，配窄件或宽件。张开、闭合、保持、抬起、落台、张开。握持中切换会停止本轮。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `human narrow open close hold lift place open` | `supported_release` |
| 反例 | `gripper wide open close` | `object_out_of_range`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

模型掌坐标原点为两接触垫中点。三种假设开口依次为 12–98、18–84、0–65 mm。关节协同上限依次为 (−60,90,95,90,80)°、(−48,76,78,76,68)° 与反向夹指单位行程。只支持单标量，捏取仅人体手支持。未使用硬件测量。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
