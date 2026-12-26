# M08　双杯选择与共享控制

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M08`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M08`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

选杯 A 或 B，确认后逐次推进。抬起时取消，检查夹持继续受支撑。另试歧义后确认和接近时插障。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `a confirm next next next next next next next next` | `stable` |
| 反例 | `b confirm next next next next cancel next` | `cancel`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

通用平面臂以米为单位，基座 (0,0.125)，两条连杆 0.28 和 0.235，法兰至掌心 0.045。关节绕 Z 轴，限位为 [−0.5,2.7] 和 [−2.85,−0.06] rad。DLS 每次最多 0.055 rad、96 次迭代，每步八次扫掠。二维图用横向标记指尖，刚体夹具沿 Z 对夹。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
