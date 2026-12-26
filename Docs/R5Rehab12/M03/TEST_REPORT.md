# M03　躯干与伸手轨迹测试报告

代码检验点 `abdafcb`。云端将 [Reach.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Reach.cs) 与 [测试](../../../Tools/R5Rehab12/M03.cs) 编译后运行全量回归。44 个断言通过。正常回放 5 步，反例 3 步，两者各重放三次，事件一致。5 组扩展场景含这两个用例。

同终点下伸臂与前倾的躯干位移分别为 0 和约 180 mm。缺失腕点时清空当前指标并暂停。Assessment06 文件导入仅给出原事件时序。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M03
dotnet run --no-build --project Tools/R5Rehab12 -- M03 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M03 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M03.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
