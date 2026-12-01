# 多指抓握与双手交接

Pinch 需要拇指与食指。Tripod 增加中指。Power 需要拇指加任意三根非拇指。可构造 `GraspModePolicy` 按优先级覆盖配置。每只手在同一时刻只拥有一件物体，按手、指和 ObjectId 保存已确认接触。空策略、重复或越界手指拒绝。

只有门禁确认的 Down 建立接触，后续 Held 延续当前接触，Contact 镜像通知不构成确认。Up 正常结束，Cancel 异常结束。每个接触流使用上游单调 Sequence，重复、倒序或错误物体的结束被忽略。手重置不清空流序号。

另一只手在同物体满足条件后进入 HandoverPending，原物主仍拥有物体。原物主正常释放时，接收手仍满足要求才转移所有权并发出 HandoverCompleted。若接收手失抓、物体更换、任一侧撤权或同批次双方失去必要触点，交接中止。双手同批次撤权不会随左右处理顺序改变所有权结果。

```csharp
if (host.TryGetContactFrame(side, out _, out var epoch, out var revision))
    host.SubmitFingerContact(observation, epoch, revision);

foreach (var transition in host.DrainGraspTransitions())
{
    if (transition.Type == GraspTransitionType.HandoverCompleted)
        UseNewOwner(transition.ObjectId, transition.OwnerHand);
}
```

完成本轮所有接触提交后查询或排空，不在观察批次中途读取。独立调用时可用 `ConsumeAuthorizedFrame` 处理同批观察，或用 `ConsumeAuthorizedEvents` 处理跨批顺序回放。调用方只可传已授权的接触事件。预测、镜像、旧帧和援助命令在宿主门禁处拒绝。

输出包含七种状态变化、物主、参与手指、模式、原因和两种序号。交接状态另有 `ReceiverHand`。逻辑不访问物理对象或解释握力。
