# A6 目标运动链位移口径校准

- 分支基线：codex/neuralife-explicit-actual-state-20261208，测试前 HEAD a9857c8ae89062c3de86861ddb37fe9cc9e1415b。
- Unity Editor：2022.3.62f3c1；Unity Test Framework：1.1.33；NUnit Engine：3.5.0.0；PlayMode 定向测试 Neuralife.VirtualHand.PlayTests.AnatomicalHandResponseLabPlayModeTests.MotionTraceMeasuresWristLocalNonTargetBoneDisplacementOnActualElenaRigs，结果 Passed，耗时 2.71 秒。
- 测试结果：1/1 通过；XML 为 A6-target-chain-exclusion-playmode.xml。
- 轨迹：schema neuralife.anatomical-hand.motion-trace.v3，978 帧；压缩文件 A6-target-chain-exclusion-motion-trace.json.gz；未压缩 SHA-256 bbc7a0511b8a4cfcd0b983e25c395cd5a3a260671353b7015495e792a52e3325。
- 采样帧：Left 手通道 0，实际控制值 0.974222；直接映射骨骼 1，目标骨骼及其后代 11。
- 目标关节局部旋转 RMS 10.039859°；目标链位置 RMS 0.013152351 Unity units，分母 11。
- 目标链以外位置 RMS：独立复算 0 Unity units，导出值 0，分母 58/58。右手分母 69，位置 RMS 0 Unity units。
- 计量坐标与单位：每个 Elena 骨骼原点在当前 FirstPersonWrist 局部坐标系的位置；Unity units，未推断为米。
- 视觉约束核查：腕部运行时构建器禁用旧 cuff renderer 并生成裸前臂视觉；本次自动化测试检查运动轨迹，不承担最终视觉/蒙皮验收。
- 轨迹复算：A6-target-chain-exclusion-summary.json 保存独立复算的分母、RMS 和哈希。压缩包解压后应得到原始 JSON 轨迹。
