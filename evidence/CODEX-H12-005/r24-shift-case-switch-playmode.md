# R24 Shift 大小写切换 PlayMode 回执

- Unity：2022.3.62f3c1，DX11；R24 工作区 PlayMode Test Runner。
- 用例：`SpatialShiftAndLetterUseTwoIndependentFingerEpisodes`。
- 结果：选中运行 1 项，通过 1、失败 0；PlayMode 列表共 129 项，其余 128 项未运行。
- 代码载入核对：测试源码修改时间为 2026-12-08 01:51:04（Asia/Shanghai）；`Neuralife.VirtualHand.PlayTests.dll` 修改时间为 01:52:29；本次导出与截图生成于 01:53:07。

测试通过左手拇指按住 Shift，右手小指空间触碰 A；释放 A 后，Shift 仍保持，随后释放 Shift，再用右手小指触碰 B。结果依次输出大写 `A` 和小写 `b`。所有触键都通过共享 Host 空间接触链，测试断言两个手指身份、键位、按下与释放 episode 及 Shift 状态。

导出 JSON 摘要：参考文本 `Ab`，最终文本 `Ab`，CER `0`，接受按下 3 次，拒绝 0 次，导出时活动 episode 0。按下事件是 `Left.Thumb/Shift`、`Right.Pinky/A` 和 `Right.Pinky/B`（输出键 `b`）；每次均有对应释放。

证据文件：

- `r24-shift-case-switch.json`：完整实验导出和逐事件时间戳。
- `r24-shift-case-switch.png`：PlayMode 外部视角截图。

该测试输入源是 `software_replay_slider_control`，`measured_device_input=false`，未启用自动辅助。截图和指标只能证明软件回放空间接触链，不代表真实设备或人体运动表现。

首次运行暴露了测试参考文本仍为 `A` 的夹具错误：触键最终为 `Ab`，因此导出指标检查拒绝。将参考文本同步为 `Ab`、完成程序集刷新后重跑，最终版本通过；失败运行没有被作为成功回执。
