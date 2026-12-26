# M08　双杯选择与共享控制测试报告

代码检验点 `abdafcb`。云端将 [SharedArm.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/SharedArm.cs) 与 [测试](../../../Tools/R5Rehab12/M08.cs) 编译后运行全量回归。81 个断言通过。正常回放 10 步，反例 7 步，两者各重放三次，事件一致。5 组扩展场景含这两个用例。

错目标、换杯、移杯、障碍、取消和低抬升碰撞均已覆盖。独立仿真检查接触及支撑，见 [刚体复现](../../../Tools/R5Rehab12/Physics/PHYSICS.md)。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M08
dotnet run --no-build --project Tools/R5Rehab12 -- M08 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M08 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M08.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
