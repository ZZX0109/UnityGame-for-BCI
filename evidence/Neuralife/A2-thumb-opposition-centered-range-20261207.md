# Neuralife A2 跟进：拇指对掌居中控制范围

日期：2026-12-07
状态：隔离候选，尚未验证或验收。

## 精确版本

| 项目 | 版本 |
| --- | --- |
| 生产基线 | ZZX0109/UnityGame-for-BCI @ a0fb6473cadd44de2255b57c502783893540dea2 |
| 本分支上一提交 | 858bccecc2c6cdf561a9636dc4df544f84a8ca5d |
| 本次代码提交 | d372079804b215a02f58c87430d80dee7d259fd7 |
| 分支 | codex/neuralife-a2-geometry-flexion-20261207 |

既有的位置屈曲候选说明见 A2-position-flexion-followup-20261207.md。本次提交只补上对掌通道范围处理，不改变 A2 尚未验收的状态。

## 变更

候选独立映射中的对掌通道 3 采用居中语义：0.5 为参考姿态，范围两侧分别表达参考方向的反向和对掌方向。旧逻辑只输出 0.5 到 1，未使用下半区。新逻辑将拇指基部到食指基部的掌面投影作为径向参考，根据掌面纵向轴确定对掌符号，再把拇指第一段的掌面有符号角映射到 0..1。正好相反的端点采用确定性规则映射到 1。该量是几何代理信号，不代表指尖接触。

| 文件 | 修改 |
| --- | --- |
| Assets/VirtualHand/Scripts/Runtime/Tracking/HandJointRetargeter.cs | 候选模式的拇指对掌改为掌面有符号角和完整居中范围；旧 FillControls 路径未改。 |
| Assets/VirtualHand/Tests/Editor/HandJointRetargeterChannelTests.cs | 增加右手和镜像左手位置夹具，覆盖中位、居中值下半区、上半区及端点。 |

文件 SHA-256：

| 文件 | SHA-256 |
| --- | --- |
| HandJointRetargeter.cs | 620ECEA145B968F3265B6804423838F059E0879325309C2A0F9536AECCF1945A |
| HandJointRetargeterChannelTests.cs | 836BA6E2B42BB3B08C82CCF0F32D7011EB9CB637F63AFDF332BD0BC50FC57D73 |

未修改 NeuralifeDemoController、VirtualHandHost、HandInputRouter 或 HandRigDriver；未增加另一条骨骼写入链。

## 验证状态

- git diff --check：通过。
- EditMode、PlayMode、构建及实际 Elena 场景验证：未运行。管理调度器当前状态为 SAFE_STOP。
- 本提交没有对应测试 XML 或运动轨迹；旧提交的结果不作为本提交的验证证据。
- 更新的 Editor 测试使用合成 Pose，尚未执行，也不是人体测量。

## 限制

1. 该估计依据拇指第一段方向，不能证明拇指指尖触达目标或发生接触。
2. 左右手只在镜像合成夹具中覆盖；实际 Elena 骨骼、真实追踪坐标和局部轴尚未校准。
3. 本次不构成 A2 验收。需要 SAFE_STOP 解除后运行测试并采集当前提交的 XML、轨迹和实际双手场景证据。
