# M09　模拟卧室控制测试报告

代码检验点 `abdafcb`。云端将 [Home.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Home.cs) 与 [测试](../../../Tools/R5Rehab12/M09.cs) 编译后运行全量回归。92 个断言通过。正常回放 16 步，反例 6 步，两者各重放三次，事件一致。4 组扩展场景含这两个用例。

验证重复确认、跨轮旧回执、离开、迟到、未选动作、离线和恢复。时钟早于本次动作选择的意图被拒绝。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M09
dotnet run --no-build --project Tools/R5Rehab12 -- M09 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M09 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M09.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
