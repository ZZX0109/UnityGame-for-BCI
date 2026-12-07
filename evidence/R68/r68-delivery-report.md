# R68 腕臂接缝运行证据

## 结论

本轮是保存 Prefab 的 PlayMode 验证轮，没有改运行时代码，也没有发现可复现的腕部动态接缝缺陷。双侧各自驱动前臂旋前/旋后后，Elena 腕部标记相对身体腕部的校准后旋转漂移为 0°，位置残差分别约为 0.12 μm 和 0.03 μm。

本轮**不能进入统一生产版本**：它补充的是腕部接缝证据，不是完整 A1–A6 交付；`BilateralUpperLimbController` 尚未由 Game03 的生产场景或 `StreetCrossingFullBodyBinding` 创建和配置。截图仅证明准备流程中的身体内嵌手和 overlay 手可分别渲染，不证明实际第一人称/外部视角切换。

## 基线与提交

- 本轮开发基线：`52cb224c0f5ccd098202ed50b023d8a2d7045084`（R66 证据提交）。
- Game03 清洁集成基线：`50a69610f9e31c1f588e11db49360a1c883a38ef`。
- UnityGame R20 参考：`a0fb6473cadd44de2255b57c502783893540dea2`。
- 验证和证据提交：`00f613e8082592ed694f5de4a05795661078004c`。
- 本交付说明提交：单独提交，避免代码证据提交自引用。
- 冻结 Blackboard：v3259，SHA256 `4b3fa39cf7e0d4d35d66e515fdf7fa397255b2eb75ae75e12e8fe7c1110d5212`；scheduler 为 `SAFE_STOP`，未启动正式周期。

基线、归属、受保护资产 GUID 与哈希列于 `baseline-manifest.json`。R68 开发前记录，保护文件重新核对 17 项，内容及 `.meta` 指纹不匹配数为 0。生产工作区 `C:\Users\Ait\Desktop\Neuralife\Unity\Game03-Integration` 保持只读；记录时该目录为 `integration/fullbody-game03`、HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`，有 32 个脏路径。

## 修改内容

- 新增 `Assets/VirtualHand/Tests/PlayMode/UpperLimbR67WristSeamPlayModeTests.cs` 和 Unity `.meta`。
- 新增基线归属清单、三份定向 PlayMode XML、运行指标 JSON，以及两张诊断截图，详见 `evidence/R68/`。
- 未修改运行时、生产场景、人体/手部 Prefab、已验收手部资产、Host、Router 或原有骨骼驱动器。完整差异可由 `git show --stat 00f613e8082592ed694f5de4a05795661078004c` 查看。

## 方法与调用链

测试加载真实保存资产 `FirstPersonFullBody.prefab` 与现有 `FirstPersonHands.prefab`，按绑定器准备顺序执行 `ElenaWristAligner.HealBody` → `AvatarSkinQuality.Apply` → `AvatarWristCuffFit.Apply` → `BodySkinTintApplier.Apply`。之后在隔离测试根对象上配置既有 `FullBodyPoseController`、`VirtualHandHost` 和 `HandInputRouter`，添加 `BilateralUpperLimbController`，并左右侧分别提交 `forearmPronationDeg = +30°/-30°`。

控制器经 ROM/速度约束后将关节状态应用到既有完整人体骨骼；手部仍通过原 Host/Router 及 `FirstPersonWrist` 绑定链连接。测试先捕获身体腕部到手部腕标记的中性相对四元数，再在运动后测相对偏移变化。测量阶段不再调用 `ElenaWristAligner.AlignNow()`，因此不会用重新校准掩盖运行时漂移。

## 定向验证

- Unity `2022.3.62f3c1`，Direct3D11，软件仿真。
- `wrist-seam-playmode-r3.xml`：`ProductionPreparedSavedBodyShowsEmbeddedHandsAndOverlayAsSeparateVisualLayers`，通过 `1/1`。
- `wrist-seam-runtime.json` 保存了 Prefab 路径、准备顺序、双侧度量、Unity/图形信息和仿真标记。
- 本轮未运行 EditMode 测试；本轮没有运行时源代码改动，也没有扩大到全量测试。

| 指标 | 左侧 | 右侧 |
|---|---:|---:|
| 内嵌 Elena 腕标位置残差 | 1.20×10⁻⁷ m | 2.98×10⁻⁸ m |
| 内嵌手腕标记校准后旋转漂移 | 0° | 0° |
| overlay 腕根位置残差 | 0 m | 0 m |
| overlay 腕根旋转残差 | 0° | 0° |
| overlay 腕标位置残差 | 0 m | 0 m |
| overlay 腕标校准后旋转漂移 | 0° | 0° |
| 内嵌手根到身体腕原点距离（记录值，未设为失败阈值） | 0.0277082 m | 0.0277081 m |

内嵌模型腕标的中性旋转偏移约为 45.652°，overlay 腕标约为 117.566°。这些是模型/骨骼基准轴相对偏移，测试将其作为中性校准量，不把其误报为动态旋转误差。Cuff fit 在测试实例中各处理一个 mesh（每侧改变 2,129 个顶点）；未保存或覆盖原资产。

阈值沿用 0.02 m 既有软件接缝参考及 H06-111 已接受的 0.1° 软件旋转目标；它们不是临床阈值，也不代表临床有效性。测试没有量化肩、肘位置误差、骨段长度漂移、肘翻转、全身姿态切换连续性、真实运动抖动、追踪丢失恢复时间或真实人体表现。

## 失败记录和限制

- `wrist-seam-playmode.xml` 初次运行因对导入模型按侧别限定骨名而失败；实际左侧 Elena 模型沿用右侧 GLB 的骨名。改为侧别优先、另一侧名回退后通过。
- `wrist-seam-playmode-r2.xml` 因测试把模型绝对腕骨轴与身体轴直接比较而失败，记录到约 117.566° 静态参考偏移。改为捕获中性相对四元数并只测运动漂移后，r3 通过。这是测试定义修正，不是运行时修复。
- `BilateralUpperLimbController` 当前由隔离 PlayMode 测试添加。源代码注释标明 `FullBodyPoseController` 是唯一骨骼写入者，且控制器通过既有 `IHandPoseProvider` 路由手指输入；但当前 `StreetCrossingFullBodyBinding` 没有创建/绑定该控制器，`Assets/StreetCrossing/Scenes` 场景也没有其组件引用。R69 应先解决经授权的生产接线，再做场景运行验收。
- 当前证据是软件仿真；不构成真实人体运动、康复效果或临床标准验证。

## 生产建议

保留本轮作为腕部连接验证证据，不将其单独合并为统一生产版本。进入 A4 验收前，需在独立、授权的工作区把上肢控制器接入 Game03 现有完整人体链，保留唯一骨骼写入者、原 Host/Router 和 Elena 资产，并在实际保存场景中验证左右侧、姿势和视角。当前可复用的既有证据不能替代该接线与运行检查。
