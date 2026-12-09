# Neuralife 手臂共享运行时 R3：Game04 验证

## 范围

只开发上肢控制。肩、肘、前臂、腕和手部由同一运行时承载；躯干与身体坐标系只作为固定校准参考，不开发躯干、下肢或全身运动控制。Game04 原有控制器仍适配共享运行时，`FullBodyPoseController` 继续作为唯一骨骼写入端。

## 本轮改动

- 验证与 Game03 相同的共享 `UpperLimbRuntime` 双侧输入帧接口：左右帧、各自的时间静默限制和运行时可用状态都先完成校验，再由 Game04 适配器一次性验证/提交两个关节目标。
- 任一侧无效或成对目标回调拒绝时，两侧目标和流水位均不前移；成功后两侧才共同提交帧水位及输入回执。
- Game04 的直接双侧关节/腕命令在两个目标都通过验证后才终止已有输入帧流；非法命令不会中断先前有效流。流状态快照查询复用其现有公开接口。
- Game04 本地嵌入包与 Game03 共享包文件字节一致；保留 Game04 自己的场景绑定、关节映射和骨骼写入路径。
- 手臂 Prefab 的显式锁骨字段为空，但现有 `FullBodyPoseController` 从上臂父级解析 `clavicle_l` / `clavicle_r`；左右 `supportsClavicleArticulation` 均为真。骨骼审计没有发现独立肩胛骨；不把肩胛运动伪装成上臂根节点位移。躯干维持固定参考。
- 骨骼碰撞判断仍是几何代理，不表示真实人体组织接触。

## 基线和分支审计

- Game04 固定生产参考：`a0fb6473cadd44de2255b57c502783893540dea2`。
- Game04 原型基线 HEAD：`1369549cc5722f6937110519369be06ede48e3c8`；固定参考是该原型基线的祖先。
- Game03 固定参考：`50a69610f9e31c1f588e11db49360a1c883a38ef`；Game03 原型基线 HEAD：`3066e1d52f2a983b8c293f1adbae4f990add3b85`。
- 已复核研发分支 HEAD：
  - `origin/codex/upper-limb-forearm-r1`: `262e37b37f75a164c8ab4360aee48dd4b0deacaf`
  - `origin/codex/upper-limb-game04-r58-anatomical-jcs-20261207`: `08d0671a501b4901a88250905bb5eced9299e75b`
  - `codex/upper-limb-game04-shared-core-r1-20261208`: `44da4744cfcfa815b1c7bd6f454285876bdfd18f`
  - `codex/upper-limb-game03-r75-posture-matrix`: `30000d3882f77efc10efe8992165a6f40cf9bfaf`
  - `codex/upper-limb-runtime-r1-20261208`: `f153bdbe04e492d6b46560f406959fce6875550a`
- Game03 与 Game04 的验证仍在各自隔离 worktree；没有替换控制器，也没有合并两个项目历史。
- Unity：`2022.3.62f3c1`。修改前原型 HEAD 作为本轮工作基线；本轮没有创建提交。

## 定向测试

| 覆盖 | 测试 | 结果 |
| --- | --- | --- |
| 共享成对动态运行时 | `UpperLimbRuntimeBilateralMotionTests` EditMode | 4/4 通过 |
| 单侧输入帧状态机回归 | `UpperLimbRuntimeInputFrameTests` EditMode | 7/7 通过 |
| Game04 适配器双侧帧成对提交/拒绝及直接命令保流 | `BilateralSourceFramesCommitAndRejectAsOnePairOnGame04Adapter` PlayMode | 1/1 通过 |
| Game04 失追保持、恢复和真实骨骼读回 | `ArmOnlyRuntime_HoldsPoseOnLossAndResumesRealBoneReadback` PlayMode | 1/1 通过 |

手臂链读回补充验证见 `../ARM-ONLY-CHAIN-R4/README.md`：肩带骨骼审计 1/1、arm-only prefab 用例 6/6 通过；40 组双侧独立通道读回的最大关节角及 FK 旋转残差为 0，骨段长度最大残差 `1.64e-7 m`，对侧臂和躯干锚点漂移均为 0。42 帧平滑读回的腕 FK 残差 `2.81e-7 m`，骨段长度残差 `2.24e-7 m`。

合计 13/13 通过，0 失败。首次 Game03 编译检查发现集成测试需要一个控制器流快照转发方法；添加后两个项目均重新编译并运行定向用例。没有复跑冻结的 R57、R58、B6、B7 用例。

## 骨骼读回证据

R3 新增验证集中于双侧输入帧原子性，没有新采集运动轨迹。以下读数来自隔离原型 R2 的 Unity 软件模拟轨迹，作为既有读回证据保留，不代表真实传感器、患者或临床结果：

- 新鲜输入腕部移动 `0.07028975 m`；失追保持漂移 `0 m`；恢复后移动 `0.02161682 m`。
- 最大骨段长度残差 `1.19e-7 m`；FK 腕残差 `8e-8 m`；对侧手臂及固定身体锚点漂移均为 `0`。
- 轨迹阶段：`start`、`fresh`、`stale_held`、`recovered`；R2 文件：`../SHARED-MOTION-R2/game04-arm-runtime-trace.json`。
- 独立通道读回：`../ARM-ONLY-R3/game04-independent-joint-channel-readback.json`；锁骨/肩部实际运动读回：`../ARM-ONLY-R3/game04-arm-only-shoulder-cut-runtime.json`。

## 结果文件

- EditMode：`game04-bilateral-runtime-editmode.xml/.log`、`game04-inputframe-runtime-editmode.xml/.log`
- PlayMode：`game04-bilateral-source-frames-playmode.xml/.log`、`game04-runtime-recovery-regression-playmode.xml/.log`
- `SHA256SUMS.txt` 校验本目录说明和测试结果；`SOURCE-SHA256SUMS.txt` 校验相关适配器及测试源码；`PACKAGE-SHA256SUMS.txt` 列出共享包内容。Game03 与 Game04 包副本逐文件核对一致。

未改动 Game04 生产参考；未启动合并、推送或发布。
