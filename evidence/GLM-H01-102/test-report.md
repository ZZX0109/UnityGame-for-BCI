# GLM-H01-102 — ElenaNativeRigProfile 双侧 Editor 校验

## 交付

1. **`Assets/VirtualHand/Scripts/Editor/ElenaRigProfileValidator.cs`**：
   - 从**实际 prefab 引用**读取每侧的
     `HandRigDriver.nativeProfile`（不硬编码资产路径；多个 driver 引用
     不一致时报 FAIL note）；
   - 通道开合局部四元数 → swing-free 的 q_open→q_closed 增量，导出
     骨局部轴与角度（q 与 -q 视为同一旋转；端点法只能观测轴线方向、
     不能观测轴符号——显式标记 `signAmbiguous`）；
   - 类型化判定：**OK** / **UNOBSERVABLE**（零差、开合相同 q±、缺映射、
     空绑定数组）/ **FAIL**（骨路径缺失于 rig 或骨架导出、精确重复
     绑定行；同 control 多骨为合法契约不算重复）；
   - 排序契约：按侧、通道、路径。
2. **`ElenaRigProfileValidatorExporter.cs`**：batchmode
   `-executeMethod …ExportDiagnostics` 导出双侧诊断 CSV。
3. **`Tests/ElenaRigProfileValidatorTests.cs`**（Editor 测试 asmdef，
   9/9）：真实双资产证据 + 定向合成边界（缺路径、重复绑定、多骨同
   通道非重复、零角、q/-q 相反四元数、空数组、轴角导出）。

## 真实双侧发现（evidence/GLM-H01-102/bilateral-diagnostics.csv）

- 42 条通道行全部 OK（每侧 21 条：20 控制通道 + 关联骨复用行）；
- **实际左右差异**：两个 prefab（ElenaHand_L/R）的
  `HandRigDriver.nativeProfile` 引用的是**同一个**
  `ElenaNativeRig_R.asset`（guid 4bb3abbb…）——左侧没有独立 profile
  资产，左右差异因此为 0 行（逐行 L==R）。此不对称由验证器以
  `ProfileAssetPath` 可观测化并在测试 `RealAssets_BilateralDifferenceIsReported`
  中钉死，供后续任务（H02-107 等）决断；
- 所有通道轴符号 `signAmbiguous=True`：由开/闭端点Four元数出发只能
  观测轴线，符号不可观测（数学事实，非缺陷）。

## 测试

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Editor.Tests.ElenaRigProfileValidatorTests
  -testResults evidence/targeted.xml -logFile evidence/targeted.log
```

- 退出码 0；9/9 passed / 0 failed
- targeted.xml SHA-256：
  `6c28698db7311680288f66c8db69a55b010c34c94654c327d61d5ef415df68da`
- 日志已脱敏（residual Ait: 0）

## 边界

- Editor-only 校验；不修改任何控制路径、profile 资产与 prefab
- 无新硬件/数据集/真人使用；全部证据来自仓库内已冻结资产
- 未宣称设备/患者/临床性能
