# Game04 双臂版 v1.0.0

版本标签为 `game04-dual-arms-v1.0.0`。实验场景是 `Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity`，使用同目录下的双臂专用 Prefab。

## 打开测试

1. 在 Unity Hub 添加检出的仓库根目录，使用 Unity `2022.3.62f3c1` 打开。
2. 在 Unity 菜单选择 **VirtualHand → P0 Tests → Open Lab**。Game 视图会进入 Play 模式并设定双侧肩旋 +30°。
3. 在左侧 **关节** 面板拖动滑块。用同一菜单下的 **Wrist IK 90 Degrees**、**Wrist IK 179 Degrees** 和 **Wrist IK 181 Degrees** 跑三组腕目标，左侧状态栏会显示接纳结果和候选误差。点 **Shoulder +30 Degrees** 可回到双臂对照姿态。

## 版本内容

- 场景显示裸露上臂、前臂、手腕和手掌。前臂轴转沿皮肤分配，腕部蒙皮在前臂和掌根之间连续变形。
- 双侧同号肩旋采用镜像方向。IK 接纳使用场景的位置和朝向误差门槛，并保留上一个已接纳目标。
