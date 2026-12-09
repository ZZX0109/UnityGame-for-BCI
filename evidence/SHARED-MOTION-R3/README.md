# Neuralife 手臂共享运行时 R3：Game03 验证

## 范围

只开发上肢控制。肩、肘、前臂、腕和手部由同一运行时承载；躯干与身体坐标系只作为固定校准参考，不开发躯干、下肢或全身运动控制。Game03 原有 `FullBodyPoseController` 仍是唯一骨骼写入端。

## 本轮改动

- 共享 `UpperLimbRuntime` 新增双侧输入帧成对接收：左右帧、各自的时间静默限制和运行时可用状态都先完成校验，再由 Game03 适配器一次性验证/提交两个关节目标。
- 任一侧无效或成对目标回调拒绝时，两侧目标和流水位均不前移；成功后两侧才共同提交帧水位及输入回执。
- Game03 适配器公开只读流快照查询，供状态观测和测试核对；保留其既有手部路由、ROM、碰撞代理及骨骼写入职责。
- 手臂 Prefab 的适配器可选锁骨字段为空，但这不表示骨架没有锁骨：绑定网格含 `clavicle_l`、`clavicle_r`，现有 `FullBodyPoseController` 从上臂父级解析锁骨，左右 `supportsClavicleArticulation` 均为真。骨骼审计没有发现独立肩胛骨；不把肩胛运动伪装成上臂根节点位移。躯干维持固定参考。
- 骨骼碰撞判断仍是几何代理，不表示真实人体组织接触。

## 基线和分支审计

- Game03 固定参考：`50a69610f9e31c1f588e11db49360a1c883a38ef`（`Game03-Repair`，工作区干净）。
- Game03 原型基线 HEAD：`3066e1d52f2a983b8c293f1adbae4f990add3b85`；固定参考是该原型基线的祖先。
- Game04 固定生产参考：`a0fb6473cadd44de2255b57c502783893540dea2`；Game04 原型基线 HEAD：`1369549cc5722f6937110519369be06ede48e3c8`，固定参考是该原型基线的祖先。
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
| Game03 适配器双侧帧成对提交/拒绝 | `BilateralSourceFramesCommitAndRejectAsOnePair` PlayMode | 1/1 通过 |
| Game03 双侧关节与腕目标拒绝原子性 | `BilateralJointAndWristAdmissionsRejectWithoutChangingEitherTarget` PlayMode | 1/1 通过 |

手臂链读回补充验证见 `../ARM-ONLY-CHAIN-R4/README.md`：肩带骨骼审计 1/1、arm-only prefab 用例 4/4 通过；40 组双侧独立通道读回的最大关节角及 FK 旋转残差为 0，骨段长度最大残差 `1.64e-7 m`，对侧臂和躯干锚点漂移均为 0。

合计 13/13 通过，0 失败。首次编译检查发现新增集成测试需要一个控制器流快照转发方法；添加后重新编译并运行以上定向用例。没有复跑冻结的 R57、R58、B6、B7 用例。

## 骨骼读回证据

R3 新增验证集中于双侧输入帧原子性，没有新采集运动轨迹。以下读数来自隔离原型 R2 的 Unity 软件模拟轨迹，作为既有读回证据保留，不代表真实传感器、患者或临床结果：

- 36 帧；腕目标残差 `0.0055970065 m`；肘部位移 `0.0050132331 m`。
- 对侧腕漂移 `1.19209289550781e-7 m`；固定身体锚点位置和旋转漂移均为 `0`。
- R2 证据文件：`../SHARED-MOTION-R2/game03-arm-runtime-trace.json`。
- 独立通道和锁骨运动读回文件：`../GAME03-ARM-ONLY-R1/game03-independent-joint-channel-readback.json`、`../GAME03-ARM-ONLY-R1/game03-arm-only-runtime.json`。

## 结果文件

- EditMode：`game03-bilateral-runtime-editmode.xml/.log`、`game03-inputframe-runtime-editmode.xml/.log`
- PlayMode：`game03-bilateral-source-frames-playmode.xml/.log`、`game03-bilateral-admission-regression-playmode.xml/.log`
- `SHA256SUMS.txt` 校验本目录说明和测试结果；`SOURCE-SHA256SUMS.txt` 校验相关适配器及测试源码；`PACKAGE-SHA256SUMS.txt` 列出共享包内容。Game03 与 Game04 包副本逐文件核对一致。

未改动 Game03-Repair；未启动合并、推送或发布。
