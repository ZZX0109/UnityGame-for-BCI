# 双指夹取的跨引擎回放

`Assets/Editor/NeuralifePinchValidation.cs` 在 Unity Editor Play Mode 中用独立物理场景模拟两个指垫夹持圆柱。入口位于 Editor 目录，不随 PICO 安装包发布，不读设备输入。这里测的是物理模型差异，不能据此判断人的握力或实际设备的持稳能力。

## 回公司后执行

1. 在此分支用项目指定的 Unity 版本打开一个空场景并进入 Play Mode。建议不要同时运行其他任务。确认物理层 Default 与自身允许碰撞。工具不会更改全局重力、固定步长或层设置。
2. 在菜单选择 **Neuralife → Biomechanics → Export pinch comparison (Play Mode)**。选择项目 Assets 外一个新的 JSON 文件，例如 `pinch-unity.json`。脚本同步执行 3 × 1,200 步，结束后卸载测试场景。已有文件不会被覆盖。
3. 在本目录按 README 安装 MuJoCo 依赖。把下列命令中的 Unity 路径指向上一步的实际输出。每次复测需使用新的输出目录。

```sh
python lab.py --out run-mj demo --physics
python lab.py --out pair-01 compare run-mj/simulation.json /path/to/pinch-unity.json
```

4. 在 `pair-01/results.json` 核对三档摩擦系数 0.1、0.4、0.8。检查首次双侧接触、开始抬升后失去双侧接触的时间、是否抬高 25 mm、提前掉落与保持段的最大相对位移。记录 Unity 版本、物理设置和两份原始输出。比较程序返回非零或有 excluded 时，先检查输入和缺测。
5. 改动一个参数时同时更新两端配置，重新生成两套记录。只用同一输入的对应样本作比较。

## 如何读差异

- Unity 用 X 向右、Y 向上，MuJoCo 用 X 向右、Z 向上。日志中的 x_cmd_m 沿各指向外的局部轴，负值代表夹紧。z_cmd_m 表示两指共同向上移动。指垫初始中心距中线 40 mm，高 50 mm，单垫质量 40 g。位置控制增益 950 N/m，阻尼 10 N·s/m，附加滑动阻尼 1 N·s/m，两端均补偿指垫自重。
- 初始圆柱半径 30 mm、高 100 mm、质量 35 g。Unity 用 48 边凸网格近似圆柱，使用局部场景手动步进和等效重力。PhysX 和 MuJoCo 的摩擦与接触求解不同。
- t 从 0 到 1.199 秒。每步首先读取姿态与接触，再向前积分 1 ms。Unity 的 pad_count 由 ComputePenetration 的几何重叠给出。MuJoCo 的计数来自接触列表。两者在接触边界上可能不同，先核对抬升和相对滑移。
- 云端已核对 C# 与 Python 的场景常量及 1,200 个输入采样。Unity 物理解算、导出文件和实际双引擎比较仍需在目标 Editor 执行。
