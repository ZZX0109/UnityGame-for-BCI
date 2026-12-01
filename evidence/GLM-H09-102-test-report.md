# GLM-H09-102 测试报告

**任务**: 抓握时约束、摩擦、惯性、滑移和掉落的仿真处理（P1, LONG-TERM-V112-102）
**基线**: 8c053ab；worktree `glm-h09-102`（agent/glm-h09-102）
**运行时间**: 2026-12-01 14:12:15Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH09102Tests`）：**6/6 通过**（exit 0）
- XML SHA-256：`9f8088843e1f322ee5b4a8a1b0bfa5f44e553ea56c0501f9e5445457ab3e3beb`

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/H09/glm-h09-102.cs` | `GLMH09102Runtime`：确定性合成抓握物理（hold demand = m·g + 惯性需求；grip = squeeze×μ；Euler 滑移积分；SlipOut/SlipExceeded/Cancelled/Released 终态）+ `GraspPhysicsConfig` + `GraspDiagnostics` |
| `Tests/GLMH09102Tests.cs` | 6 个确定性 EditMode 测试 |

## 场景覆盖

1. 未注册配置的对象拒绝抓取；注册后可抓
2. 强摩擦握持（grip 24N >> demand 1.96N）：60 步零滑移零损失，demand/grip 公式断言
3. 弱握持（grip 1.5N < demand 4.9N）：滑移累积至容差 → SlipOut 自动终局
4. 惯性：静止时不滑（2.4N grip > 1.96N demand），5 m/s 运动抬升需求后开始滑移
5. Cancel=drop、Up=released 终态区分
6. 校验：dt 非正/非有限抛 ArgumentException；Held 非 terminal；free 对象上 Step/EndHold 为无操作 None

## 关键实现决策

- **滑移模型**: 摒弃每步重置的 ½at² 代理（60 步仅累计 0.87mm，物理上也不对——把位移当每步瞬时量），改为 Euler 滑移速度积分（a=(demand−grip)/m，v←v+a·dt，s←s+v·dt），episode 范围 object-local，物理意义正确且可在容差时限内触发终局。
- **标签纪律**: 全部数值为合成仿真观测（日志行注明 N/mm），无 Rigidbody 写入、无真实力声明、无共享 contact/grasp owner 改动。
- **终态语义**: Cancel（tracking 丢失）→ drop；Up → released；自动终局（SlipOut/SlipExceeded）发生在 Step 内。

## 调试过程（诚实记录）

WeakGrip 测试两轮失败：先疑 ½at² 增量过小，改 Euler 后仍失败；诊断梯定位到断言顺序问题——episode 终局移除后 `Diagnostics()` 返回 default（slip=0），断言读到的是空结构而非仿真失败。重排断言（loss kind 优先、诊断条件读取）后通过。实现本体 Euler 修复是必要的，断言顺序是测试侧缺陷。

## 边界说明

- 无 .Time/.Input；无依赖安装；无 push/merge；共享 router/contact/grasp owner 只读。
- ASTRA-DEV（H09-151 matcher，REVISION）建议审阅：其"物理参数只作为 H09-102 合成仿真配置、不据此修正接触"的边界与本实现一致。
