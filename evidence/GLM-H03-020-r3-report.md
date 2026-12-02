# GLM-H03-020 rework 3 报告

**审查来源**: static independent review of ead3d02（v8 打回）
**worktree**: `glm-h03-020`，r2 基线 @ead3d02
**路由**: new-provider/glm-5.3-flash max，0 CNY

## 三点闭环

1. **asmdef 编译门**：`VirtualHand.Runtime.asmdef` 增加 `versionDefines { com.unity.xr.hands >=1.4.0 → HAS_XR_HANDS }` 与 `Unity.XR.Hands` 程序集引用——装包即激活 wrapper（`R3_Asmdef_CarriesXRHandsVersionDefineGate` 读 asmdef 文本断言，fail-then-pass）。
2. **生产 seam 单调消费钟**：`ITrackedJointSource.TryGetJoints(side,out)` 不再用 `_observationTime` 自比（r2 使每个样本恒 fresh）；消费钟每次 seam 评估推进一个名义 tick（1/60 s），观测钟停滞时恰在窗口过期点被拒（`R3_SeamOverload_StaleObservation_RefusedAtActualSeam`）。
3. **单调守卫**：带参重载拒绝倒退的评估时间（`R3_SeamOverload_ConsumerClockIsMonotonic`）；消费钟随 Stop 重置。

## 结果

- 定向 EditMode **14/14 绿**，exit 0（`evidence/GLM-H03-020-r3.xml`，sha256 `fcb48768b003d399dff0dc89dda57e41c9d4e61dcd293be1f2fdeac3ac867a03`）
- 迭代：首轮 13/14——seam 测试初版无时间流逝概念，改为显式 tick 模型后全绿；诚实保留 XML/log。

## 局限

真包/真设备路径仍属结构审查（包不可得）；tick 模型是消费钟的离散近似，真路径由 HAS_XR_HANDS 下的事件钟供时。无设备/人体声明；无 push/merge/装依赖；单 commit。
