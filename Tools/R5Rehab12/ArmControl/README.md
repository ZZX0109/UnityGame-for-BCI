# M08 腕部转角分配与避障复核

本目录提供独立的抓放轨迹策略及物理对照试验。代码从同级 `Arm3D` 目录载入机械臂、任务生成器、碰撞计算与动力学执行器。旧入口不载入本目录，也不会改变其默认行为。

[查看中文复现实验、结果及边界](../../../Docs/R5Rehab12/ArmControl/README.md)

- `policy.py` 在轨迹通过原始路径检查后评估姿态变化，为大转角试次重排腕部运动。
- `compare.py` 提供同场景配对回放及只读接触诊断。指定 `--strategy baseline` 或 `--strategy controlled`。指定 `--stress` 只运行大转角附加组。
- `report.py` 核对样本配对和对象参数，生成汇总与异常清单。
- `diagnostics.py` 在旧四例上隔离限速和转角分配的作用。`plot_contact.py` 从逐帧数据重画图。
- `python -m unittest -v test_control` 验证输入保护、轨迹、末端姿态和故障响应。

仅限离线 PyBullet 合成仿真，不含外设控制、Unity 接口或现场验收。
