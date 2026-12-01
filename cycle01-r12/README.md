# R12 双手生产集成

共同基线为 `34457cc26c26af2785824053ca2e6cb9390220d4`。Kimi K3 的原始本地审计提交为 `7c91eb7c4044cd3bf6ac5a856e77ebf86ebeb1ab`，其测试和测量矩阵已纳入 R12。发布版移除了本机路径和原始日志，运行脚本接收 Unity 路径参数。 [Kimi 审计发布](https://github.com/ZZX0109/UnityGame-for-BCI/tree/codex/kimi-k3-control-audit-release/cycle01-kimi)

## 生产调用

1. 常规 FirstPersonHands 的预制体和构建器绑定 ControllerHandPair、HandInputRouter、XRHandsPoseProvider 和 VirtualHandHost。26 关节通过原追踪桥、每侧流段、稳定滤波和现有 FillControls。追踪腕位失效时使用已有的控制器标定与 Grip。
2. ControllerHandPair 生成候选，由唯一的 HandInputRouter 驱动左右手。BeforeRender 只刷新腕部和显示，同一追踪修订只写一次。镜像复制操作侧的显示控制。
3. 按侧声明的来源纪元可在无样本时撤权。纪元随每侧读取锁定。低于时戳水位的单独一包是乱序。租期或明确断流触发 Lost，重新接纳触发 Recovered。
4. VirtualHandHost 的逐指接触入口要求宿主明确授信的设备来源、已路由的新修订，以及该指的腕、远端指节和指尖有效性。每手每指每修订仅受理一次。缓存、镜像、回放、预测和控制器 Grip 不能生成新的逐指接触。撤权按现有状态机发 Cancel，恢复后须先分离再进入。

当前工程的原生光学输入仍待接入。宿主提供碰撞几何；四项生产链验收使用标准预制体和可控软件输入。

## 验收

| 范围 | R11 对照 | R12 |
| --- | --- | --- |
| 全量 EditMode | 371/371 | 377/377，退出码 0，包含 Kimi 6/6 |
| 全量 PlayMode | 69/72 | 73/76，退出码 2 |
| R12 新增生产链用例 | 不适用 | 4/4 |
| Elena 20 通道 | Kimi 独立基线测量 | 每侧 20/20 有局部骨骼响应，8/8 负对照 |

两次 PlayMode 测试的三项失败及实际读数一致，分别为搬运方块的蒙皮穿透、双手捏合接触补丁、回放拿取前张手穿透。旧骨架测试在测试实例上解除路由器以继续直接测量原驱动器，生产预制体锁通过新用例验证。

Unity 2022.3.62f3c1 以 D3D11 运行。以下命令中的 project 和 out 分别是工作树及结果目录。Kimi 生成数据可由 NEURALIFE_K12_AUDIT_DIR 重定向。

```powershell
& $unity -batchmode -force-d3d11 -projectPath $project -runTests -testPlatform EditMode -testResults "$out/r12-accepted-EditMode.xml" -logFile "$out/r12-accepted-EditMode.log"
& $unity -batchmode -force-d3d11 -projectPath $project -runTests -testPlatform PlayMode -testResults "$out/r12-accepted-PlayMode.xml" -logFile "$out/r12-accepted-PlayMode.log"
```

R11 对照和 R12 的 XML、日志与失败比对位于本机 ops/virtual-hand-dev/evidence/reviews/codex-r12-runtime-20261201。 [冗余审计](RedundancyAudit.md)
