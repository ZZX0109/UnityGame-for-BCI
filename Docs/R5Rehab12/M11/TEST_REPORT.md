# M11　虚拟末端迁移测试报告

代码检验点 `abdafcb`。云端将 [TerminalHand.cs](../../../Assets/VirtualHand/Experiments/R5Rehab12/Core/TerminalHand.cs) 与 [测试](../../../Tools/R5Rehab12/M11.cs) 编译后运行全量回归。64 个断言通过。正常回放 8 步，反例 4 步，两者各重放三次，事件一致。8 组扩展场景含这两个用例。

窄件 40 mm 三种均可放好。宽件 78 mm 夹爪无法夹持。信号饱和、缺失、倒序、滑落和无支撑释放分别覆盖。原 Elena/RH5 资产尚未接入。

从仓库根执行，第一条可单独复测本模块。其余两条输出逻辑步骤。

```bash
dotnet run --project Tools/R5Rehab12 -- test M11
dotnet run --no-build --project Tools/R5Rehab12 -- M11 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M11 fault
```

[实跑摘要](../Evidence/cloud.log.txt) · [预期事件](../../../Tools/R5Rehab12/Expected/M11.jsonl) · [扩展结果](../Evidence/trials.csv)。全量命令退出 0。Unity 运行与现场测试待验证，不能从合成事件得出设备或临床结论。

## 原始模型配置复核

在补充提交 `c92a715` 上运行 `python -B Tools/R5Rehab12/check_profiles.py ../scratch/protocol-review`，退出 0。复现时可先在仓库根目录运行 `git fetch origin r4/bci-motor-control-lab`，然后用 `.` 代替最后一个参数。直接从原有 ElenaNativeRig_R.asset 读取 openControls 和 fistControls，从固定 R4 提交读取 G2Model.json。101 个归一化开度点覆盖 Elena 20 个控制量与 RH5 13 个仿真驱动量，验证 1,818 个主动及从动关节限位。RH5 两个侧摆通道保持中立，读数单位为仿真弧度。未载入实体关节表或驱动器。该检查不验证三维接触或模型开口的实测范围。
