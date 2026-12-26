# M02　镜像与双侧协同

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M02`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M02`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

先选练左或练右。打开单侧受限后比较直通与镜像，再试混合权重和意图确认。张开、翻掌、碰杯、握住、释放、返回。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `left mirror open roll reach close open back` | `returned` |
| 反例 | `right intent open roll reach close loss` | `loss`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

蓝色为两侧原始输入，绿色为投影输出。身体局部 X 向右，腕中点定平面。骨骼旋转使用反射共轭与目标 bind 姿态，拇指上限 65°，其他演示关节 100°。关节估算不属于实测。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
