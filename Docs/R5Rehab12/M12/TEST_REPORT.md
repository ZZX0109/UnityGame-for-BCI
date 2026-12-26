# M12　观察与运动想象测试报告

代码检验点 `abdafcb`。云端将 [Imagery.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Imagery.cs) 与 [测试](../../../Tools/R5Rehab12/M12.cs) 编译后运行全量回归。81 个断言通过。正常回放 13 步，反例 5 步，两者各重放三次，事件一致。6 组扩展场景含这两个用例。

已测持续静息、标签改写、拒判、重复、过期、旧会话、乱序、重握和同帧 STOP。显示延迟和真实准确率待有授权信号与对齐时钟。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M12
dotnet run --no-build --project Tools/R5Rehab12 -- M12 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M12 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M12.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
