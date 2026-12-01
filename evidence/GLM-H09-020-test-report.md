# GLM-H09-020 测试报告

**任务**: 非键盘物理交互基线（P1, P3-NONKEYBOARD-PHYSICAL-BASELINE）
**基线**: 8c053ab（accepted tracking/contact base；依赖 GLM-H08-014 / GLM-H03-011 / DS-H09-020 全部 ACCEPTED）
**运行时间**: 2026-12-01 13:52Z（Unity 2022.3.62f3c1 batchmode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.PhysicalHandInteractorTests`）：**9/9 通过**（exit 0）
- 定向 PlayMode（`Neuralife.VirtualHand.PlayTests.PhysicalHandPlayModeTests`）：**2/2 通过**（exit 0）
- XML SHA-256：
  - EditMode `847923862d8d5ee7b37c66e439884525447e798f9cc1a565b69b5eef445b0cee`
  - PlayMode `826ff2bb3047bf8264ed76343ec5f07895a50cb69b6649b59b2b37273b17b256`

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/Runtime/Interaction/PhysicalHandInteractor.cs` | `PhysicalHandInteractor`：仅消费 H08 `FingerContactStateMachine` 事件的对象权威模型（Push/BeginGrasp 语义为多指汇聚→Grasp/UpdateGrasp=Held/Release），Push、Grasp、Hold、Rotate、Release、Drop 动作记录；穿透/滑移/掉落模拟度量 |
| `Tests/PhysicalHandInteractorTests.cs` | 9 个 EditMode 测试，覆盖规格 edge cases |
| `Tests/PlayMode/PhysicalHandPlayModeTests.cs` | PlayMode：真实 H08 状态机 → interactor 端到端，cube/cylinder/button 夹具 |

## 规格 edge cases 覆盖

1. **两指**: 单指=Push 候选，第二指汇入才确认 Grasp（2 指阈值可配）
2. **两手**: 右手按另一对象不能窃取已 held 对象的权威
3. **握持中丢失**: Cancel（非伪造 Up）→ episode 以 Drop 结束，`CurrentMetrics.Dropped=true`
4. **对象切换**: 遵守 H08 规范顺序 Cancel(ObjectSwitch)（旧对象）先于新对象 Down；权威随新 episode
5. **重复终结**: 同一手指第二 terminal 是 no-op；重复 Down 不能在释放后重新抓取
6. **高速/重复 terminal**: DuplicateTerminals 测试内覆盖

## 关键实现决策

- **对象权威**: 任意时刻最多一个 active episode（`_current`）；free 对象上的首指开启 episode，凑满阈值指即 Grasp，否则保持 Push。Joining finger 通过 HashSet.Add 的返回值判重，重复手指不会虚增指环。
- **Drop vs Release**: episode 终结来源区分 Cancel（丢 tracking=Drop）与 Up（显式 Release）；显式 `Release()` 只在持有时成功一次。
- **度量即模拟观测**: `ReportPenetration/ReportSlip` 由调用方（物理代理）注入观测值，取历史最大；无任何真实力声明。
- **证据日志**: 所有消费的 H08 事件保留在 `ConsumedEvents`（可清空），供审计。
- 修复过程：episode 结束后 `_current=null` 使 `CurrentMetrics` 回 default 丢失 Dropped 信息——引入 `_lastMetrics` 保留最近一次终结 episode 的度量。

## 边界说明

- 无键盘/字母逻辑（规格 forbidden_scope）；接触核（H08）零改动，本任务只是事件消费者。
- 未使用 .Time/.Input 命名空间；场景为程序化夹具（CreatePrimitive），无依赖安装、无 push/merge。
- PlayMode 通过真实 `FingerContactStateMachine.Step→DrainEvents` 路径驱动，非 mock 事件。
