# R17 Astra 修复测试记录

Unity 2022.3.62f3c1，2026-12-01，图形模式使用 `-batchmode -force-d3d11`。

| 验证 | 结果 | Unity 退出码 | 证据 |
| --- | --- | --- | --- |
| R16 冻结基线 EditMode | 471/471 | 0 | 本轮本地 `baseline-EditMode.xml` |
| R16 冻结基线 PlayMode | 81/81 | 0 | 本轮本地 `baseline-PlayMode.xml` |
| R17 修复后 EditMode | 504/504 | 0 | [NUnit XML](astra-repair-editmode.xml) |
| R17 修复后 PlayMode | 83/83 | 0 | [NUnit XML](astra-repair-playmode.xml) |
| H09 与 H10 构建 | 3 个场景生成并保存，几何与掌内数据已导出 | 0 / 0 | `build-geometry.log`、`build-palm.log` |
| Elena 重复导出 | 两次导出文件哈希一致 | 0 / 0 | `elena-export-1.log`、`elena-export-2.log` |
| 源 GLB 独立复算 | 138/138，四份源资产 SHA-256 匹配 | Python 0 | [逐绑定记录](BindPose-Source-Verification.json) |

按 NUnit 完整用例名比较，R16 的 471 个 EditMode 和 81 个 PlayMode 用例全部保留。R17 分别新增 33 和 2 个。修复前的内部 R17 迭代用例总数为 491 和 119。收敛 H10 记录器时移除了那次迭代的 38 个旧合成 PlayMode 用例，换成同一 Recorder 的测试和两个真实场景 PlayMode 用例。新 H10 专项为 13 个 EditMode 和 2 个 PlayMode 用例。骨骼导出 5 个、几何 9 个 EditMode 用例通过。

首次加载真实 H10 场景时，采样器因已被 Router 占用的骨骼缓存失败。修复采样后发现 Host 启动会重新启用已禁用的 Router。只对实验实例移除 Host 和禁用实时输入后，两组场景用例通过。生产 Host、Router、RigDriver 未发生改动。

全量 EditMode 写出的无关诊断场景和 H05 夹具在收集证据后已从集成分支的工作树恢复到原版本。Unity 原始日志、基线与最终 NUnit XML、逐次执行参数及退出码一并留在本机相邻证据目录 `../r17-astra-raw-evidence`（相对项目根目录）。Git 提交包含最终 NUnit XML。
