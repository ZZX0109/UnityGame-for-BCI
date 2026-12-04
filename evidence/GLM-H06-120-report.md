# GLM-H06-120 交付报告：Sleeve-free 生成器默认

## 交付内容

### 1. 默认生成不再创建腕部织物袖口
`FirstPersonHandPrefabBuilder.cs`：
- 新增 `BuildToPath(string prefabPath, bool includeWristCuffs)`；
  `Build()` 菜单项默认以 `includeWristCuffs: false` 生成，重新生成
  prefab 不再恢复被手工清理的织物袖口节点。
- `BuildHand` 增加 `includeWristCuffs` 参数；仅显式 opt-in 时才调用
  `FirstPersonWristCuffBuilder.Build`（legacy 诊断预览保留可达）。
- 官方 prefab 资产零改动（prefab 所有权归 Codex，本任务只改生成器
  与临时测试）。

### 2. 测试（新文件 FirstPersonHandPrefabBuilderTests.cs，3 条）
- `DefaultBuild_OmitsWristCuffsAndKeepsStructure`：默认生成零袖口
  节点，且 2 个 HandRigDriver / 2 个 FirstPersonWrist 完整保留。
- `OptInBuild_PreservesLegacyCuffPreview`：显式 opt-in 保留袖口预览。
- `BothVariants_ShareBoneAndMeshStructure`：开关两变体的
  SkinnedMeshRenderer 数量、sharedMesh 引用、bones 数组逐骨名一致
  （结构性身份按 spec 对比骨骼/绑定，不比对嵌套 prefab 实例的
  非稳定节点名）。

### 3. 配套
- `VirtualHand.Tests.asmdef` 补 `Neuralife.VirtualHand.Editor` 引用
  （spec targets.planned 的测试文件需要引用 Editor 生成器）。

## 验证
- EditMode 定向套件：**3/3 通过**
- evidence/targeted.xml、evidence/targeted.log（已脱敏，残留 0：
  仅剩 Unity API 名 Wait/Traits 等无关子串）

## 纪律与边界
- 未触碰官方 Elena prefabs、骨骼、网格、蒙皮权重、rig map、碰撞体、
  接触采样器、袖口资产与许可文件。
- 未新建 .Time/.Input 命名空间；无新依赖；无包升级。
- 测试临时产物（Tests/Temp）已清理，不入库。
