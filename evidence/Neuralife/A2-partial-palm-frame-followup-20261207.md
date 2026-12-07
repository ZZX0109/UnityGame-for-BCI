# Neuralife A2 跟进：部分追踪下的掌面参考系

日期：2026-12-07
状态：隔离算法候选，未运行测试，未验收。

## 精确版本

| 项目 | 版本 |
| --- | --- |
| 生产基线 | ZZX0109/UnityGame-for-BCI @ a0fb6473cadd44de2255b57c502783893540dea2 |
| 候选父提交 | 199e40bebfe545ad01b827b40146b7bffe5ec876 |
| 本次代码提交 | bd9f1d382447e83af4a8e56cf714bb07b13ac805 |
| 分支 | codex/neuralife-a2-geometry-flexion-20261207 |

## 变更与原因

此前独立控制候选只有在 Palm、IndexMetacarpal、MiddleMetacarpal 和 LittleMetacarpal 四个位置全有效时才构造掌面参考系。任一位置缺失，屈曲会退回无符号三维夹角，展开与对掌则不更新；侧向展开可能被误记为屈曲。

现在候选先使用 Palm，Palm 缺失时使用 Wrist；横向参考取有效食指/中指/无名指/小指掌骨基点中的最外两点，至少需要两个有效基点。纵向优先使用中指掌骨相对参考原点的方向；中指掌骨缺失时使用 Wrist 到 Palm；两者不足时，使用剩余掌骨基点质心在横向轴上的投影。若最终帧退化，仍返回不可用，不伪造法向量。

| 文件 | 修改 |
| --- | --- |
| Assets/VirtualHand/Scripts/Runtime/Tracking/HandJointRetargeter.cs | 在独立候选模式中，以剩余掌部/掌骨点估计掌面框架；旧 FillControls 路径不变。 |
| Assets/VirtualHand/Tests/Editor/HandJointRetargeterChannelTests.cs | 增加左右镜像的合成失追用例，分别屏蔽 Palm、中指掌骨、小指掌骨，并检查 8° 食指展开仍输出通道 7 = 0.7、通道 4 屈曲保持 0。 |

文件 SHA-256：

| 文件 | SHA-256 |
| --- | --- |
| HandJointRetargeter.cs | E7FED59FA3AD2901AF8D41B242BC4A3CFC878EB1D7CF78BB5F67F878EE14348E |
| HandJointRetargeterChannelTests.cs | 47C5410D502C862943178892CB50809F183ABCB8525B9A94B84ED58FBB8F2C14 |

## 检查与限制

- git diff --cached --check 和提交的 git show --check：通过。
- 没有运行 EditMode、PlayMode、构建或实际 Elena 场景。管理调度状态在变更时仍为 SAFE_STOP。
- 新增夹具是 Unity 合成 Pose；测试未执行，不能代表光学设备丢帧或真实人体数据。
- 当有效非拇指掌骨少于两个，或最终法向量退化时，掌面帧不可用；当前候选还会对可测关节使用无符号夹角回退，仍可能把侧向偏转混入屈曲。这一退化处理需在后续同输入对照中单独评估。
- Wrist/Palm 和掌骨质心回退尚未用 Elena 实际场景校准；本次不构成 A2 阶段验收。

没有修改 NeuralifeDemoController、VirtualHandHost、HandInputRouter 或 HandRigDriver，没有增加第二条骨骼写入链，也没有合并生产分支。
