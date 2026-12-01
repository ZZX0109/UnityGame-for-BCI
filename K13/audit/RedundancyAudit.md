# K13 验收与冗余审计

- 保留冻结基、解码、结果四路及抓握协调向前入口。保留原 Python H15 为唯一训练实现，移除重复的 Unity Jacobi 拟合。用户和辅助共用基投影，辅助增量不加均值且保留未裁剪值。
- 保留 R12 单一写入者、腕部标定、光学追踪优先级和公开 26 关节契约。新增的有租期意图入口复用 IHandPoseProvider，输出仍由 HandInputRouter 写入。HandRigDriver、FingerContactStateMachine 和项目依赖配置保持原样。
- 抓握协调对确认的接触事件做聚合，不重复碰撞检测、接触去抖、跟踪资格或骨骼解算。宿主把同一观察批次送入协调器，防止接收手同步松开时误报交接。Source Epoch 既有撤权入口负责驱动重置。
- 初始 K13 代码的集成说明试图直写已接管的 HandRigDriver，现已改为宿主与路由调用。原实现还会用孤立 Held 创建接触，且无法阻止同批次双方释放时误交接。现有测试复现了这些边界用例。
- 独立 R12 已验收代码为 `cbf1bd3`，Kimi 原交付为 `910ba99`，参考 Python 为 BCI-Game `c7c11610`。本分支没有改动独立工作树中的提交。

| 测试 | 测量 |
| --- | --- |
| 全量 EditMode | 385/385，退出码 0，含新增 K13 8 项 |
| 全量 PlayMode | 75/78，退出码 2，含新增 K13 2/2 |
| 交叉数值 | 4 个固定 Python 案例的四路 20 通道输出，最大容差 2e-6。零权重与反事实额外做逐位比较 |
| R12 PlayMode 基线 | 73/76，三项失败的测试名、失败断言和实际结果与 K13 一致 |

失败留在既有任务范围，分别是搬动方块的蒙皮穿透、双手捏合时缺少接触补丁、回放拿取前张手穿透。Unity 使用 2022.3.62f3c1、D3D11、无过滤器。实际本机 XML 和日志由工作台保存。

```powershell
& $unity -batchmode -force-d3d11 -projectPath $project -runTests -testPlatform EditMode -testResults "$out/editmode.xml" -logFile "$out/editmode.log"
& $unity -batchmode -force-d3d11 -projectPath $project -runTests -testPlatform PlayMode -testResults "$out/playmode.xml" -logFile "$out/playmode.log"
```

验证涵盖合成意图、真实 Elena 骨骼和软件接触门禁。实时 EEG 模型、光学设备采集和游戏物理约束需要独立联调。
