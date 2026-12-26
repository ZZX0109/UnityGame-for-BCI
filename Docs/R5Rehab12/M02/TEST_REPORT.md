# M02　镜像与双侧协同测试报告

代码检验点 `abdafcb`。云端将 [Mirror.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Mirror.cs) 与 [测试](../../../Tools/R5Rehab12/M02.cs) 编译后运行全量回归。73 个断言通过。正常回放 8 步，反例 7 步，两者各重放三次，事件一致。5 组扩展场景含这两个用例。

覆盖两次反射、侧别撤销、受限直通与镜像、握持中断流、重标定及空手回杯。纯回放标记为 demo_complete。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M02
dotnet run --no-build --project Tools/R5Rehab12 -- M02 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M02 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M02.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
