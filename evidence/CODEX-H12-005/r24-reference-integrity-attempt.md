# R24 试次文本完整性增量记录

## 基线与提交

- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\codex-h12-005-r24-interactive-input-20261207`
- 分支：`codex/h12-005-r24-interactive-input`
- R24 代码起点：`ef52701dfbee79d3ed179e7ed00fe92a5d4acdc8`
- 授权 R20 基线祖先：`a0fb6473cadd44de2255b57c502783893540dea2`
- 本地实现提交：`72e6389add19236f30334a438b91c1dadd91d4b6`
- 资产 GUID 与文件归属记录：沿用 [R23 基线清单](r23-baseline-manifest.json)

## 实现改动

只修改实验室专属 `IntegratedDexterousInputLabDriver` 及其 PlayMode 场景回归用例。trial 请求时冻结参考文本；等待旧接触 episode 清空后启动时保留该快照；运行期间界面显示只读参考值；结束后可编辑下一次的参考文本。导出始终使用当前 trial 的冻结参考文本。输入结果文本改为只读显示，避免绕开指尖接触事件直接编辑最终文本。

现有空间 Q 键回归现在会在 trial 开始后故意改写可编辑字段，再通过右手中指的实际 Elena 指尖空间接触输入 Q，最后断言导出仍为 `reference_text="q"`、`final_text="q"` 且 CER 为 0。新测试成功运行后写入 `r24-reference-frozen-keyboard.png` 和 `r24-reference-frozen-keyboard.json`；目前两项运行产物尚未生成。

## 验证状态与限制

- `git diff --check`：通过。
- Unity 2022.3.62f3c1 编译：未完成验证。
- 定向 PlayMode 测试 `Neuralife.VirtualHand.PlayTests.CODEXH12005ScenePlayModeTests.UserControlledArbitraryFingerTypesSpatialTargetAndReleases`：未运行，因此没有本增量的 XML 回执。
- R24 Editor 在尝试打开场景时进入持续超过 14 分钟的 `Hold on` 状态。关闭请求未结束该进程后，只终止了本轮启动的 R24 Editor PID 41380；R72 Editor 未操作。R24 工作树仍在 `72e6389...` 保持干净。
- 同期可见 Windows Explorer 正在执行按 `Library` 搜索结果的批量删除。查询明确排除了 Game03 与 R23 路径，但未排除 R24 路径；实际受影响目录未独立确认。为避免与该操作争用，本轮没有重启 Unity 或重建缓存。
- R23 已验收截图和 XML 属于旧基线证据，不能作为本修复的运行证明。本轮没有实际人工自由输入记录，也没有真实硬件或人体实验。

## 当前结论

参考文本与输出文本的完整性修复已形成可审查的本地代码提交，但尚未编译、定向运行或形成新鲜人体 Prefab 运行截图。该增量不能据此声明验收或进入统一生产版本。未修改公共 Host/Router/接触状态机、H12-020/H12-105 所属文件、受保护人体资产；未启动 SAFE_STOP 正式周期、未推送、未合并、未提交 `REVIEW_PENDING`。
