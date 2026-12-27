# W02 双手穿入复测与只读调试

目标是用同一批输入比较额外显示修正前后、实际模型骨骼三者的差异。保留原来的接触求解、指对门槛、握持计时和物理层。以下选项默认全部关闭，只在获准的工程复验环境使用。桌面使用命令行参数，Android 使用启动 Intent 中同名布尔额外字段，编辑器使用组件字段。

| 用途 | 桌面 | Android 或 Inspector |
|---|---|---|
| 仅测量，保留项目原有显示处理 | `-nlMeasureCrossPalm` | BareHandDualArmRig.measureCrossPalm |
| 增加指根旋转，同时测量 | `-nlCorrectCrossPalm` | BareHandDualArmRig.correctCrossPalm |
| W02 倒奶调试文本 | `-nlGripReadout` | BareHandContactCheck.showGripReadout |

## 头显和编辑器

- 用既有 W02 训练入口进入倒奶。F7 切换原始和模型骨架，F8 保留原调试行，F9 切换新增只读面板。Android 端可只用启动选项显示，不依赖键盘。桌面训练场景可用 `-nlTraining`。
- 面板记录渲染帧、最后一个物理步、XR 序号、左右手缺关节位图、距 Unity 收到帧的时间、腕部局部 Z 和手掌局部 Y 轴、额外修正前后掌心代理穿入和位移。缺失位图第 0 位为腕，第 1 位为掌，关节按 XR Hands 顺序排列。首次异常帧只对面板打开后的缺测和帧龄异常有效。查看完整异常时间线用 [手部离线回放](hand_debugger.py)。
- 每个容器可见持有手、确认支撑、弱支撑已用毫秒、跟随误差、上次实际解除的步号及原因。TIMRL 对应拇、食、中、无名和小指。候选两指间隙依次列出，dot 是其接触法线点积，越接近 −1 越相对。十六进制 confirmed pairs 位序为 01、02、03、04、12、13、14、23、24、34。候选对不能证明已抓起。
- F10 固定最近 120 个渲染帧以内的文本，左右方括号逐帧查看，再按 F10 返回。场景、评分、骨架与记录继续实时运行。切换练习或隐藏面板会清除缓存。只有另行在 Inspector 打开 `allowLocalReviewScreenshots` 并按 F12 时才请求 Unity 保存屏幕截图。截图保存在本地 persistentDataPath，可能是镜像画面，须核对设备实际支持。冻结时只有文本属于历史帧。
- 关闭面板的复测也要记录同一试次的对向支撑证据时，两个条件都启用原有 `-nlGripEvidence`。仅开面板不额外保存手掌姿态。不要上传原始记录及截图。

## 如何比较

1. 两次运行固定同一输入、设备、校准、模式、游戏版本和视角。先开测量，再单独开额外旋转，勿同一会话中途改配置。W02 现有日志路径为 persistentDataPath 下的 contact-check-*.ndjson。也可以在原 Android `replayHandContact` 路径重放同一 hand-contact.jsonl，两份输出各自取 mapped-replay-*.jsonl。该显示重放未重演握持物理，不能用来宣称持有事件一致。
2. 用 Python 3.9+ 从本目录处理获准的本地副本。单次日志可以独立验证。双文件模式需同一输入逐帧匹配，两趟独立手动操作一般不匹配。

```sh
python3 -B cross_review.py /local/candidate.ndjson
python3 -B cross_review.py /local/baseline.ndjson --candidate /local/candidate.ndjson
python3 -B -m unittest -v test_cross_review
DOTNET_ROOT=/path/to/dotnet8 bash check-core.sh
```

3. 先核对 pairs、skipped、comparable_ms 和 blocked_digits。核查器要求同一来源、时间、坐标原点、完整有效位和模型显示状态。缺手、未配对、隐藏和无效帧不会补零。仅在帧号与双侧样本连续、原点相同、间隔小于 75 ms 时累计上一帧的穿入时间并计超过 20 mm 的位置跳变。没有连续区间时两者均留空。成对有效帧按全手最大深度统计 P95 和超过 0.025 mm 的帧比例，容差用于序列化误差。输入与持有摘要分别核对。缺少 tracked-training/1 物理记录时 same_ownership 留空。
4. 对照 pre_extra、corrected、model 以及 max_model_error_mm。pre_extra 已经过项目原本的双手、桌面、物体约束。原始 XR 保留在 tracked，既有 preDisplay 和 corrected 是尚未包含腕部 IK 平移的目标姿态。测量行 crossPalm.before 存入额外旋转前的 26 个实际目标位置，wristShift 把 corrected 还原到同一追踪坐标。model 则读取已绑定的骨骼。工具用记录的轴和角度独立旋转所有指节并重算深度，拒绝轴向、长度、对侧掌心关联或汇总不一致的数据。

## 适用范围

[CrossPalmArc](../../Assets/VirtualHand/Experiments/BareHandFreedom/CrossPalmArc.cs) 沿用 [离线几何对照](display_probe.md) 的有界搜索。每根指三段圆头代理，对侧掌心为按掌宽缩放的球，参考半径 20 mm。围绕指根对整根手指作刚性旋转，最大 35°，分离后按 60 ms 时间常数衰减。缺帧、时钟异常、换试次、换原点及隐藏时清除旧补偿。只支持双臂映射或 W02 的倒奶模式。倒奶额外检查每段四个点，若新姿态增加桌面或容器代理的压入则拒绝这根指的修正。未增加接触、碰撞体、事件或得分。

.NET 8 独立几何回归的直指示例从 11 mm 降至 0，转角 12°。4,725 个合成掌心位置中 1,545 个深度减小，681 个最终仍有穿入。两者可以重叠。无解的指根、指缝、实际网格、掌面曲率、未采样位置和连续物理过程不能由这个球形代理证明。实际模型可见性指蒙皮处于启用和活动状态，不证明已出现在每个眼睛的画面中。

还需在 Unity 运行 BareHandFreedomTests 和 CupGuardTests，真机核对左右手旋转方向、贴桌与杯沿、完整握持与主动张开、持有序列、帧耗、文字可读性和截图路径。未验证前不作为患者训练设置。
