# W02 杯壶抓取对照实验

在同一构建比较两种策略。先用工程样本运行单测，再在公司本地验证目标 Unity 编辑器与 PICO。只有训练桌倒奶模式的杯和壶使用候选策略。独立单杯检查、切菜、开盖、套笔帽、托盘及掌内操作保持原判据。

## 启动和回退

默认沿用基线。在已有训练入口启动时，任选下列方式启用候选。启动参数不负责选择场景。

- 在 BareHandContactCheck 组件上启用 Guarded Pour，再放置训练桌。
- 桌面启动参数增加 `-nlGuardedPour`。若原本通过 `-nlTraining` 选择训练桌，保留该参数。
- Android 启动训练包时传布尔 Intent extra `guardedPour=true`。使用已知的测试包和实际启动 Activity，重新启动进程。避免覆盖正式安装。

在日志中确认模式 0 的 `gripPolicy` 为 `pour_guard_1`。回退时取消组件选项、去掉参数和 Android extra，重新启动并核实 `baseline`。旧日志没有此字段时可继续复盘，独立标注对照要求新构建明确记录策略。构建、固件和辅助开关另行登记。

## 如何判定

1. 沿用 W02 的手指代理和真实跟踪输入。先检查不同手指在同一物体上的相向支撑，再由接触状态机与双手协调器确认持有。进入阈值 0.8 mm、退出阈值 2.5 mm、进入需两次确认。抓住后抬高多少、任务是否完成须分开查看。
2. 候选的近距离恢复要求之前确有拇指和对指支撑，且仍在原侧。双侧间隙都略超退出阈值时，只有总和不超过 6 mm、当前法线点积不高于 −0.7、两指相对原侧法线点积各不低于 0.85，才增加等待机会。原有受压跟随、换指去抖和明确张开判据继续生效。第一次弱支撑起最多 65 ms，晚到的新样本不能续期。
3. XR 仍报告追踪但某手缺少关节更新标志时，完整旧帧序号必须对应前一帧，且距上次该手测量不足 45 ms。仅原持有者可暂停等待。保持旧弹簧目标并减弱驱动，不重发关节，不补接触，不旋转驱动。弱支撑与丢更新同时出现时取先到期者。真失追、坐标原点改变、无效关节及 Dynamic 停更到期均取消持有。恢复中支撑掩码为零，暂停计分。超时取消后先撤离，再从外部接近。
4. 增加杯壶局部坐标下的指尖扫掠判断。检查起点或终点已压入外壁的跨芯跳变。被动指节碰撞体额外检查与杯轴最近处并阻止跨芯跳变。显示手指按长度分 4 至 16 段施加表面约束。显示纠正不回写原始追踪，也不产生持有证据。真实网格穿模、被动碰撞及帧耗仍需测量。
5. `recoveryKind` 记录 `near_pair`、`dual_gap`、`pressure`、`digit_change` 或 `missing_update`。候选的 `releaseReason` 仅在本物体由持有变为无人持有的物理步写出。张开、失追、弱支撑超时、穿越实体等原因描述程序判定，不能代替独立观察。

## 离线复现

在本目录运行，DOTNET_ROOT 指向本地 .NET 8 SDK。脚本直接编译生产代码 [CupGuard.cs](../../Assets/VirtualHand/Experiments/BareHandFreedom/CupGuard.cs)，无需 Unity 或网络。

```sh
bash check-core.sh
python3 -B -m unittest -v
python3 -B stability.py --demo
```

A/B 只对比近距离恢复条件。78,732 组输入覆盖三种指对、四种法线关系和每侧 81 个间隙。测试包括旧公式对照、5 Hz 合成扰动、短时关节更新缺失、失追、时间倒退、主动张开、换指和穿越杯芯。输出的条件命中次数不能换算为误掉率。Unity 端另运行 EditMode 中的 CupGuardTests 和 [原有回归用例](device-check.md)，重点看压入后跨壁、同输入两策略的状态差异、计分暂停、丢更新后复抓、连续操作帧耗及主动释放延迟。

## 独立标注与评价

对一份授权的本地训练日志，先依据独立录像标注预期动作，纳入失败试次，避免按程序解除原因重新选择窗口。以下为 JSON 格式示意。SHA-256 用该日志原始字节计算。以下命令在本地计算文件摘要并读取标注。

```sh
python3 -c 'import hashlib,pathlib,sys; print(hashlib.sha256(pathlib.Path(sys.argv[1]).read_bytes()).hexdigest())' run.ndjson
python3 -B stability.py run.ndjson windows.json
```

```json
{
  "schema": "grip-windows/1",
  "sha256": "REPLACE_WITH_FILE_DIGEST",
  "labels": "observer",
  "windows": [
    {"attempt":1,"id":4,"epoch":1,"hand":0,"task":"carry","start":40,"end":69},
    {"attempt":1,"id":4,"epoch":1,"hand":0,"task":"open","start":70,"end":85},
    {"attempt":1,"id":4,"epoch":1,"hand":1,"task":"avoid","start":40,"end":85}
  ]
}
```

物理步区间含首尾，同次同手不可重叠，0 左、1 右。只取模式 0，单文件要求同一输入来源和策略。XR 需 observer，合成日志需 synthetic。结果为 `grip-stability/1`，分手输出以下分母及计数。

- carry 预期已经持有并持续搬运。窗口起点未持有计 missedAcquire，起点持有但中途任一步失去该手的所有权计 broken。两个计数互斥，均属于 carry 分母。主动交接应另标 unknown。失去所有权不证明落地。
- avoid 预期该手不碰目标。窗口内任一步持有计 falseGrab。
- open 从观察到开始张开那一步计时，要求前一步持有，且之后覆盖至少 120 ms。首次失去该手所有权的时间差取已释放样本最近秩 P95，未释放时不补零。超过 120 ms 或一直未松开计 late，后者另计 neverReleased。120 ms 是探索用工程阈值。
- unknown 单列。缺步、跨代、该手失追、过期、时间戳缺失或倒退及不足时长的开手窗口计 unscorable。分析时同时展示排除数与比例，特别注意缺更新导致的数据缺失。没有可用分母时不估计比率。

用相同协议分别评估 A 和 B，建议固定安装版本、动作难度、辅助与物体条件，平衡先后顺序。结合独立视频核对主动松手和意外脱离，检查误抓、粘手、遮挡中断、桌面接触及虚拟手穿模。工具不提供临床解释。未经批准不得上传日志、录像或标注。
