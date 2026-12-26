# M04　左右空间搜索测试报告

代码检验点 `abdafcb`。云端将 [Search.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Search.cs) 与 [测试](../../../Tools/R5Rehab12/M04.cs) 编译后运行全量回归。74 个断言通过。正常回放 12 步，反例 4 步，两者各重放三次，事件一致。6 组扩展场景含这两个用例。

全左与全右回放的左右遗漏差分别为 −1 和 +1。中心、失帧、匹配遮挡与校准漂移单测。逐目标结果见 [search.csv](../Evidence/search.csv)。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M04
dotnet run --no-build --project Tools/R5Rehab12 -- M04 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M04 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M04.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
