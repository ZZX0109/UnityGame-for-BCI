# R24 十指输入与裸腕集成

在 Unity 2022.3.62f3c1 打开 [DexterousInputLab.unity](../../../Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity)。游戏面板的 **Hand controls** 显示左右手的手腕、独立关节和外展滑块。**Free touch** 支持自由指尖输入，**Standard touch typing** 按标准指法校验，并要求用对侧小指按 Shift。

## 集成

- 基线为 R24 的裸腕提交 `12963a1b`。场景由现有生成器从 `FirstPersonHands.prefab` 重建，保留两个裸露前臂、绑骨引用及原来的帧授权链。
- 沿用 GLM-H12-022 的文本消费职责、H12-106 的十指身份与功能键规则、H12-151 的键盘几何。独立的软件滑块值通过现有 Provider 及 Router 送入 20 个原生控制通道。软件控制仅在显式启用、回放来源以及帧验收通过时生效。GLM-H02-011 的逐关节几何解算与 GLM-H13-101 的键盘校准按各自任务维护。
- 场景的生成输入、功能键和默认双手摆位已收拢。原工作区继续保存临时导入探针、历史日志、固定腕位扫描和正在编辑的校准尝试。

## 实际场景验证

生成场景和 Direct3D 11 PlayMode 的退出码均为 0。定向验证 **11/11** 通过，数据来自软件回放。

- 十个指尖各按一次同一键，得到 `qqqqqqqqqq`，十个接触身份独立，结束时活跃接触数为 0。双手并发输入得到 `al`。[十指事件](ten-finger-input.json) · [双手事件](bilateral-input.json)
- 标准指法拒绝错误指尖并验证对侧小指 Shift。空格、退格连发、回车和钢琴单音释放通过场景检查。[测试 XML](r24-input-playmode.xml)
- 独立弯曲右食指时指尖移动 50.32 毫米，其余指尖最大移动 0.94 毫米。两个视角下左右腕各转动约 12°，测得最大腕掌接合间距为 0.000182 毫米。[第一人称初始](first-person-rest.png) · [第一人称联动](first-person-flexed.png) · [第三人称初始](third-person-rest.png) · [第三人称联动](third-person-flexed.png)
