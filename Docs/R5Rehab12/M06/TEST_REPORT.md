# M06　虚拟轮椅路线记忆测试报告

代码检验点 `abdafcb`。云端将 [Navigation.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Navigation.cs) 与 [测试](../../../Tools/R5Rehab12/M06.cs) 编译后运行全量回归。90 个断言通过。正常回放 8 步，反例 3 步，两者各重放三次，事件一致。4 组扩展场景含这两个用例。

20 个固定种子均检查封路后的可达性和距离。重复访问、死路、重叠、无解、暂停、错误物品和瞬移均已覆盖。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M06
dotnet run --no-build --project Tools/R5Rehab12 -- M06 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M06 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M06.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
