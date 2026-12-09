# 共享上肢运行时 R7：单侧失追隔离

## 范围

本轮只验证手臂：一侧版本化关节帧超时后，实际手臂骨骼保持最后姿态；对侧继续接收新帧并运动；恢复新帧后，失追侧恢复运动。身体坐标系保持固定，没有全身或躯干运动。

## 验证方法

- Unity 2022.3.62f3c1，Game03 与 Game04 各运行一个定向 PlayMode 用例，均为 1/1 通过。
- 使用两项目各自现有的 `BilateralUpperLimbController` 适配器和 `FullBodyPoseController` 唯一骨骼写入端。
- 左侧输入流在预热后停止；右侧每 40 ms 持续提交新帧。左侧超时门限为 220 ms，随后提交新单调帧验证恢复。
- 输入 provenance 标记为 `Simulated`。每项目记录 30 个阶段轨迹采样，逐样本回读肘、腕骨骼并核验 FK、骨段长度和身体锚点。
- Game03 使用裸臂 Prefab 和既有手部 Prefab；Game04 只显示裸露手臂与双手，并关闭 Animator。两端碰撞守卫均关闭以隔离失追行为。

## 结果

| 项目 | 测试 | 失追侧腕部保持漂移 | 对侧在保持期间位移 | 恢复侧腕部位移 | 最大肘腕 FK 残差 | 最大骨段长度残差 | 固定身体锚点漂移（位置/旋转） |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Game03 | 1/1 通过 | 0 m | 55.263 mm | 69.995 mm | 2.81e-7 m | 1.79e-7 m | 0 m / 0° |
| Game04 | 1/1 通过 | 0 m | 30.533 mm | 28.651 mm | 2.90e-7 m | 2.53e-7 m | 0 m / 0° |

Game04 用例在 R9 控制器来源标记改动后重新运行，结果仍为 1/1 通过。两个项目均收到左侧 `TrackingLost` 与 `TrackingRecovered` 回执；失追期间右侧流保持 Fresh，左侧实际肘腕骨骼保持且关节速度归零，恢复后左腕继续移动。该证据验证软件模拟输入与 Unity 骨骼行为，不代表物理设备测量、患者表现或临床效果。

## 文件

- `game03-per-side-loss-isolation-playmode.xml` / `.log`：Game03 Unity 测试结果。
- `game04-per-side-loss-isolation-playmode.xml` / `.log`：Game04 Unity 测试结果。
- `game03-per-side-loss-isolation-runtime.json`、`game04-per-side-loss-isolation-runtime.json`：两侧状态、修订号、实际腕部轨迹及 FK/骨段残差。
- `SOURCE-SHA256SUMS.txt`：定向测试、两个项目控制器、骨骼写入端、共享运行时和运动学代码的哈希。
- `SHA256SUMS.txt`：本目录证据文件哈希，不含自身。

## 基线与安全状态

- Game03 原型工作树 HEAD：`3066e1d52f2a983b8c293f1adbae4f990add3b85`。
- Game04 原型工作树 HEAD：`1369549cc5722f6937110519369be06ede48e3c8`。
- Game03-Repair 保护基线：`50a69610f9e31c1f588e11db49360a1c883a38ef`；Game04 保护基线：`a0fb6473cadd44de2255b57c502783893540dea2`。
- 未重跑冻结的 R57、R58、B6、B7；没有提交、合并、推送或发布。
