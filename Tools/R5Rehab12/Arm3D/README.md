# M08 三维六轴机械臂实验

进入此目录后按 [中文复现与结果](../../../Docs/R5Rehab12/Arm3D/README.md) 安装依赖和运行。使用 `python -m unittest -v test_arm` 快速核查。批量入口为 `batch.py`、`crosscheck.py` 和 `trials.py`。每个入口可通过 `--help` 查看参数。全部为独立离线仿真，无设备接口。

- `arm.py` 定义六轴坐标系、几何雅可比、阻尼最小二乘及解析逆解。
- `task.py` 生成抓放几何，计算五次插值路径、扫掠碰撞与动态障碍绕行。
- `model.py` 只使用数值参数组装 URDF。关节和惯性数据来自本实验设定。
- `dynamics.py` 驱动六轴和两个夹指，读取接触、载荷、失握及支撑。
- `render.py` 从求解过程采集三帧和折线数据。输出无真人影像。
- `film.py` 调用 PyBullet TinyRenderer、Pillow 和 FFmpeg，从同一物体两次模拟生成中文无声短片。配图和视频可独立重建。
- `diagnose.py` 逐一回放触发保护的正常试次，`paired_plot.py` 从结果表绘制配对图。
