# GLM-H08-014 — 键盘无关双手十指接触事件核心（P2-FINGER-CONTACT-CORE）

- 任务：`GLM-H08-014`（H08 / P2 / P0优先级，owner: glm）
- 执行日期：2026-11-30
- 基线：`agent/glm-h08-contact-core` @ `441de465208e50324afc7b3ff8788e85331baf9e`（开工时工作树干净）
- 任务规格 SHA256：`b215f96dd237879023e89d4b277e9083d4a4d8c8d8a8ad003c62942abe2d6e80`
- Unity：2022.3.62f3c1（`D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe`，未升级）
- 路由：`new-provider/glm-5.3-flash`，最高推理档位
- 禁止项：全部遵守——未触碰 router / TaskController / 键盘 / 追踪 provider / 公共协议；未安装依赖；未 push/merge；未改主工作树

## 1. 交付物（全部为新增文件，零修改既有源码）

| 文件 | 内容 |
|---|---|
| `Assets/VirtualHand/Scripts/Runtime/Interaction/FingerContactEvent.cs` | 枚举：Hand(Left/Right)、Finger(五指)、TruthSource(EngineCollision/ExternalTruth/InferredContact)、EventType(Contact/Down/Held/Up/Cancel)；结构体：Sample（hand/finger/object/signed distance/point/normal/时间戳/validity/truth source）与 Event（+全局单调 Sequence） |
| `Assets/VirtualHand/Scripts/Runtime/Interaction/FingerContactStateMachine.cs` | 纯软件状态机：`Step`（单样本推进）、`CancelHand`（单指/整手）、`Reset`；Events 累积缓冲 + `DrainEvents()` |
| `Assets/VirtualHand/Tests/FingerContactStateMachineTests.cs` | 20 个 EditMode 测试（覆盖规格 metrics 与全部 edge_cases） |
| `evidence/GLM-H08-014-targeted.xml`、`evidence/GLM-H08-014-full.xml`、两份 Unity 日志 | 测试证据 |

## 2. 状态机设计（关键语义）

1. **独立状态**：每 (hand, finger) 对一个独立状态槽；十指同时接触同对象互不干扰（测试 TenFingers：10 Contact + 10 Down + 10 唯一 Sequence）。
2. **Schmitt 迟滞**：进入阈值 `-0.005m`，退出阈值 `+0.005m`，两阈值之间为迟滞带——Free/PendingDown 在带内保持原相位，Down 在带内保持确认不触发 Up。
3. **Debounce**：进入需连续 2 个在区时间戳确认 Down；退出需连续 2 个离区时间戳确认 Up。单样本抖动不产生边缘（Jitter 测试：6 次抖动恰好 1 Down）。
4. **同帧幂等**：同一手指同一时间戳的重复样本被整条忽略（时间戳去重），一帧至多一个决策。
5. **对象切换顺序**：Down 状态下换对象 → 先发旧对象 Up，再发新对象 Contact（新对象走完整 enter debounce 后才 Down）；PendingDown 中换对象 → Cancel 旧未决 episode 后从头开始。Up 与新 Contact 的 Sequence 严格递增。
6. **跟踪丢失 = Cancel**：Down/PendingDown/PendingUp 任一相位收到 `Valid=false` 样本一律发 Cancel，绝不伪造 Up；重新捕获后从头走 Contact→Down 新 episode。`CancelHand` 显式接口同理。
7. **真值来源分离**：EngineCollision / ExternalTruth / InferredContact 三态随事件透传，绝不把引擎碰撞冒充真实力、握力或外部真值；核心 API 无任何力/握力语义。
8. **键盘无关**：核心类型零字母/键位/固定文本逻辑；静态守卫测试断言公共成员名不含 "key"。测试夹具为平面(ObjectId=101)与球体(ObjectId=202)两个非键盘对象。
9. **防御性输入**：非有限距离/点/法线样本被忽略；时间戳非单调（早于上次）样本被拒绝；构造参数（阈值关系、debounce≥1）非法即抛异常。

## 3. 命令与退出码

| 命令 | 退出码 |
|---|---|
| `git status --porcelain=v2 --branch` / `git rev-parse HEAD` | 0（基线 441de46，干净） |
| Unity targeted：`-runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.FingerContactStateMachineTests` | 首跑 2（5 失败，见 §5）；中程 2（12 失败，迭代中）；终跑 **0** |
| Unity 全量 EditMode：`-runTests -testPlatform EditMode`（无 filter） | **0** |

## 4. 测试结果

### 4.1 Targeted（FingerContactStateMachineTests）

`result="Passed" total="20" passed="20" failed="0"` — **20/20 PASS**。

覆盖：Schmitt 迟滞与 debounce、抖动单 Down、同帧幂等、对象切换顺序（Down→Up旧→Contact新→Down新）、PendingDown 切对象 Cancel、丢失 Cancel×3 场景（Down中/PendingUp中/重捕获）、CancelHand 单指隔离、十指双手隔离、左右隔离、全局单调 Sequence、非有限输入防御、时间乱序拒绝、真值来源透传、键盘词汇静态守卫、平面+球体同生命周期、Down-Up 无重复、构造参数校验。

### 4.2 全量 EditMode

`result="Passed" total="173" passed="173" failed="0"` — **173/173 全部通过，无回归**。

基线参考：H02-003 时代 153 项（152 PASS + 1 已知渲染失败）。本轮 173 项 = 153 + 20 新增；**此前的已知失败 `AvatarBlueOutlineRenderTests` 在本轮全量中亦通过（173/173 零失败）**。

## 5. 迭代记录（诚实披露）

- 首跑 5 失败：根因是状态机 `Events` 原设计为"每次调用清空"，与测试需要的 episode 级断言冲突。修复：`Events` 改为累积缓冲 + `DrainEvents()` 消费接口（语义更利于下游消费者）。
- 中程 12 失败：首轮测试侧补丁的 Drain 位置错误。修复：整文件重写，按"驱动若干 Step → Drain → 断言"三段式组织。
- 终跑前 3 失败：均为测试侧缓冲区索引问题（`Events[0]` 应为 `Events[Last]` 或需先 Drain），非状态机缺陷。
- 过程中两次 Unity 多实例锁冲突（EXIT=21），kill 残留进程后重跑；不影响结果有效性。

## 6. 规格符合性核对

- [x] 双手十指独立状态 + Contact/Down/Held/Up/Cancel
- [x] hand/finger/object/contact point/normal/timestamp/truth source 全字段
- [x] Schmitt enter/exit 迟滞 + debounce
- [x] 同帧幂等
- [x] 对象切换事件顺序明确（Up旧 → Contact新 → Down新）
- [x] 跟踪丢失产生 Cancel，不伪装 Up
- [x] 平面与球体两个非键盘测试对象
- [x] 零字母/键位/固定文本逻辑（静态守卫测试）
- [x] 零 Unity 碰撞冒充真实力/握力/外部真值（TruthSource 三态分离）
- [x] 未修改 router、TaskController、键盘、追踪 provider、公共协议
- [x] 单一本地 commit；未 push/merge

## 7. Commit

见下方 git log（本文件写入后追加的单一提交）。回滚方式：`revert` 该孤立提交。
