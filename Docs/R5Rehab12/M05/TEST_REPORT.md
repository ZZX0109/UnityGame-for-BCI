# M05　隐藏手与位置再现测试报告

代码检验点 `abdafcb`。云端将 [Matching.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Matching.cs) 与 [测试](../../../Tools/R5Rehab12/M05.cs) 编译后运行全量回归。57 个断言通过。正常回放 7 步，反例 3 步，两者各重放三次，事件一致。5 组扩展场景含这两个用例。

覆盖零偏差、已知偏移、角度绕回、重复确认和隐藏期间失追。四个构造样例的显示误差与匹配误差独立记录。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M05
dotnet run --no-build --project Tools/R5Rehab12 -- M05 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M05 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M05.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
