# Neuralife A3：双侧腕部解剖姿态进展

状态：**进行中，尚未通过阶段验收**。

## 基线与分支

- A3 精确基线：`48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c`（A2 双手候选路由提交）。
- 隔离分支：`codex/neuralife-a3-wrist-20261207`。
- A3 候选实现提交：`776e486ac83c2613057ff329c5ffd092e2186215`。
- Unity：`2022.3.62f3c1`。
- 已验收来源：H06-111 `681bc06dfa2c37c940b2ae8c7591e00cfaf15ab9`；H06-122 `388d041128765b27f35d47ac33fcbdbd5b3bd6be`。候选及其原始测试 XML 的审计记录见 [A1 基线审计](A1-baseline-audit-20261207.md)。
- `PhysicalGraspLab.unity` 的依赖修正取自 H06-122 精确候选的父提交 `b9f3d2f62112909373cf05134703d2189667ba78`；其场景 Blob 为 `552d29adb195d181ec567b92d030de15719163ad`。

## 本阶段文件差异

- 新增 `AnatomicalWristMotionMapper`、13 项 EditMode 测试、双侧腕部实验控制器、实验场景构建器和独立程序集。
- 新增 `AnatomicalWristLab.unity`，PlayTests 程序集增加腕部实验程序集引用，Build Settings 增加该诊断场景。
- 更新 `PhysicalGraspLab.unity`，补齐场景中抓握物体的 Rigidbody 绑定。此修正没有解决下述运行时 inactive 状态。
- 没有改动受保护的 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter` 或 `HandRigDriver`。

## 控制与骨骼映射

| 侧别/通道 | 参考系与单位 | 方向约定 | 写入目标 |
| --- | --- | --- | --- |
| 左腕 PS（前臂旋前/旋后） | 左侧独立校准；右手系前臂局部轴；UI 度数转弧度 | 默认软件参考轴 `+X`；右手中立坐标中正值为旋前 | 左 `ElenaHand_L` 的腕节 `hand.R_02`，通过授权 `SubmitWrist` |
| 左腕 FE（屈曲/伸展） | 同上；neutral quaternion 为单位四元数 | 默认轴 `+Z`；正值屈曲（掌侧） | 同上 |
| 左腕 RU（桡偏/尺偏） | 同上 | `Cross(+X,+Z)=+Y`；正值尺偏 | 同上 |
| 右腕 PS / FE / RU | 右侧独立状态与校准；同一明确标注的 `software-reference` 默认约定 | 与左侧共用轴约定；尚未用左右 Elena 骨骼读回确认符号 | 右 `ElenaHand_R` 的腕节 `hand.R_02`，通过授权 `SubmitWrist` |
| 20 个手指控制通道 | 沿用 A2 的 0–19 控制向量与 Elena 目标骨映射 | 本阶段腕部提交保留同一授权输入通道中的手指控制 | A2 映射表见 [双手重定向进展](A2-retargeting-progress-20261207.md) |

四元数组合顺序固定为 `NeutralLocal * PS * FE * RU`，每个通道 ROM 为 ±135°，分解残差上限 `1e-3 rad`。控制器按左右侧分别维护校准与读回状态；命令经 `SubmitWrist` 提交，代码未增加 Transform 直写链。当前生产资产缺少可验证的前臂骨读回，因此来源标签是显式 `software-reference`，不代表骨骼实测轴。

## 验证结果

| 检查 | 结果 | XML SHA-256 |
| --- | --- | --- |
| H06-111 EditMode | **13/13 通过** | `05FD35169994D9E24D6DBE85B9CBF6028371C979D165D53C25BBB31210903FF9` |
| H06-122 定向 PlayMode（当前 A3 树，10 项） | **0/10 通过**；10 项都在共同 SetUp 中失败 | `A4EC1BEA51B0C61C5F38826A8A8C8F422C4EE9B05F727CE48E96C81124BD4BEA` |
| 单项运行时诊断 | **0/1 通过**；仅用于定位共同 SetUp 失败 | `244EF6C3C2BE8378521D81688D31DFA3B322F1235CDB4E594EB13D6A0F826A95` |

失败发生在 `_lab.demo.EnterMode(JointControl)` 的 `ClearModeState → PhysicalGraspLabDriver.ResetLab → RestoreBodies → PhysicalGraspBody.ApplyProfile`。场景加载后，PlayMode SetUp 已找到腕部实验根对象、左右 Elena 手和 ready 的控制器；随后模式切换拒绝初始化，故 10 项测试均未运行到腕部输入、姿态读回或负例断言。

临时只读诊断日志显示，`object-202-cube`、`object-303-cylinder`、`object-101-sphere` 的 Collider 均启用且其 GameObject 有直接 Rigidbody 组件，但三者在 SetUp 时都 `activeInHierarchy=false`；此状态下 `Collider.attachedRigidbody` 为空，`TryValidate` 返回 `MissingCollider`。场景静态文件中的刚体绑定已更新，运行时对象仍 inactive。诊断测试改动已还原，提交树不含临时日志代码。

诊断日志：[runtime profile log](A3-h06-122-runtime-profile-diagnostic-20261207.log)，SHA-256（LF 规范化 UTF-8）`8132C9390B3A2F01FAE19421DA8EB9A4246030F10F2C5F878AE1DA7D4F6792E9`。表内 XML 摘要也按 LF 规范化 UTF-8 计算。

H06-122 候选自身存档的历史 PlayMode 10/10 通过 XML 属于其原始父树；该父树中的 `NeuralifeDemoController` 文件与当前生产基线不同。本阶段没有导入或修改这条受保护控制器链，不能把历史 XML 作为当前 A3 验收结果。

## 限制与后续门槛

- A3 尚未证明左右腕部独立运动、真实骨骼读回、保存恢复、ROM 拒绝或未预设组合输入；这些断言被共同 SetUp 阻断。
- 没有真实人体/光学追踪输入、运行轨迹或轨迹 SHA256；当前证据不是人体测量。
- 必须等受保护公共控制器集成产生可用的精确 SHA 后，在本隔离分支对齐经审查的依赖，再重跑腕部 PlayMode 与全套回归，并提供左右 Elena 实际骨骼读回、负例和数据轨迹，才能关闭 A3。
