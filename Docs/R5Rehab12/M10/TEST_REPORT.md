# M10　面部动作反馈测试报告

代码检验点 `abdafcb`。云端将 [Face.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/Face.cs) 与 [测试](../../../Tools/R5Rehab12/M10.cs) 编译后运行全量回归。52 个断言通过。正常回放 8 步，反例 3 步，两者各重放三次，事件一致。4 组扩展场景含这两个用例。

纯转头、已知单侧、对称、缺失、非法系数均已覆盖。另见 [模型检查](M10Face.json)、[渲染对照](M10Face.png) 与 [重建步骤](../../../Tools/R5Rehab12/Model/FACE_MODEL.md)。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M10
dotnet run --no-build --project Tools/R5Rehab12 -- M10 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M10 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M10.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。
