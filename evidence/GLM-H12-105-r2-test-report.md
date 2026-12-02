# GLM-H12-105 r2 — 场景侧可执行钢琴路径（scene-owned driver）

## 本轮范围（REWORK r2，hb-20261202-1613）

复审要求：钢琴实验必须是"场景内可执行"的端到端路径，而不是仅存在于
Editor 菜单/纯 C# 驱动；同时遵守冻结边界（测试 asmdef 不得新增非测试
引用）。

1. **测试 asmdef 还原基线**：`Assets/VirtualHand/Tests/VirtualHand.Tests.asmdef`
   回到 r1 之前的状态（移除对 Piano 的引用）。新增测试迁移至
   `Assets/VirtualHand/Experiments/Piano/Tests/`，使用独立
   `Neuralife.VirtualHand.Piano.Tests.asmdef`（仅引用 Piano + Runtime，Editor 平台）。
2. **新增 `PianoLabSceneDriver`（MonoBehaviour，场景所有）**：
   - 由 `VirtualPianoLabBuilder` 装配进场景（与 AudioSource 一起挂在根上）；
   - 唯一消费入口 `ConsumeAuthorizedBatch(IReadOnlyList<FingerContactEvent>)`：
     只消费授权批次，绝不抽取其他消费者的共享队列；
   - 走 `PianoContactPlayer` 账本；按键视觉状态 = Renderer 材质色
     （按下亮青色 / 待机深灰，确定性可截图比对）；
   - 新账本事件的 append-only 文本 trace；NoteOn 触发本地合成音频
     （可选 AudioSource，独立于授权路径，纯软件反馈）；
   - `Initialize()` 幂等：从 `Key_<note>_<id>` 命名约定重建键位表与
     渲染器表；`Awake` 调用，测试可在装配后显式再调用；
   - `BatchesConsumed` 计数 + `SummaryLine()` 供证据输出。
3. **builder 接线**：`VirtualPianoLabBuilder` 在建相机前把
   `PianoLabSceneDriver` 与 `AudioSource` 挂到场景根。

## 测试（10/10 EditMode，exit 0）

原 8 项账本/授权测试不变全过，新增 2 项场景驱动测试：

| 测试 | 验证 |
| --- | --- |
| R2_SceneDriver_ConsumesAuthorizedBatch_AndLightsKeys | 授权 Down 批次 → 1 onset、C5 键激活、trace 首行 NoteOn、Up 后释放、批次数 2 |
| R2_SceneDriver_UnauthorizedBatch_ProducesNothing | 未授权批次 → 0 onset、trace 空、按键不变色、批次数仍计 1 |

复现：

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Tests.GLMH12105Tests
  -testResults evidence/targeted-r2.xml -logFile evidence/targeted-r2.log
```

- 退出码 0；10/10 passed / 0 failed
- targeted-r2.xml SHA-256：
  `947a42eb748f5baa1825f775b73368813c41bf50135b970cb02cbd7664ee5b47`
- 日志已脱敏（<user>/<machine> 替换，residual Ait: 0）

## 边界

- 全部合成/回放软件仿真；无参与者、无临床结论、无真机/FES 输出
- 场景驱动仅消费授权事件批次，不读、不清、不抢任何共享宿主队列
- 音频为本地软件反馈，与接触授权完全独立
