# B1 人体资产与骨骼 GUID 审计

## 审计范围

- Game03 shared-core：分支 codex/upper-limb-shared-core-r1-20261208，代码版本 ad667abdf8e4aef235b8a4383d273baa19f4e9f9。
- Game04 consumer：分支 codex/upper-limb-game04-shared-core-r1-20261208，代码版本 403fdd11c41265d043bbf1afcd4361f1162c77d9。
- 资产字节以 SHA-256 比对；Unity GUID 从对应 .meta 文件读取。
- Prefab 骨骼引用从 Unity YAML 的 serialized fileID 核验。该审计未改动源模型或 Prefab。

## 资产身份对照

| 资产 | Game03 GUID / SHA-256 | Game04 GUID / SHA-256 | 结果 |
| --- | --- | --- | --- |
| 全身源模型 neutral_adult_avatar.fbx | bc0657080d058d74da38d7d00f7cb258 / 96f985bc1e4597f4437802a3629a4feea9511b2035a23ad29e4576743bab870a | 同左 | GUID 与文件字节完全一致 |
| 全身 Prefab | a48935113e7af7840b0d62fac438835e / c891d5049174726d9404972faec8e3f7fa11de485ac72be5c3c196acf51507dc | a48935113e7af7840b0d62fac438835e / f57a0977aeb57151afd55e6cfd3445302561dd1e853cff5253b0798b7f0c91cc | GUID 相同，序列化内容不同 |
| FirstPersonHands.prefab | aa867d323980c1349a248d1d48339d3f / 52a339ad6d84186fde728ab7d48c05848110716c4375ba7a10e444c9ae3a9905 | aa867d323980c1349a248d1d48339d3f / 102241bdf56bb22c274e693afff45b7ddf3915730f4a8ba4b02d9ff7811dc349 | GUID 相同，输入路由配置不同 |
| ElenaHand_L.prefab | 714ae2fc76729e34b82899778196734d / 5fc52c133b72ec7695ef59c9d4166f39d152a9cf84b0a6615eb94aaa172351e6 | 同左 | GUID 与文件字节完全一致 |
| ElenaHand_R.prefab | eb7b1c39537c77148bc2751297aee97d / 7f68d05e21cc7328574f220de51426c69f6e9be1340da19d6758cceaf36f7dbb | 同左 | GUID 与文件字节完全一致 |
| ElenaHand_R.glb | d408a0916afd87c4ab831e603864d54e / 3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58 | 同左 | GUID 与文件字节完全一致 |
| ElenaNativeRig_R.asset | 4bb3abbb17fc02447b5fbfb277dc3ce0 / b4613801530dffa5517289bd058e979f6b8ef5109b26bda4bb15ff3af9606ef9 | 同左 | GUID 与文件字节完全一致 |
| HandProportions.asset | 7a1c4e5b9d3f4a2e8b6c0d1e2f3a4b5c / c9c84e920d96a5554a86b6069c36e5d41234ceb88117300de157733cd56c8a5e | 同左 | GUID 与文件字节完全一致 |

## 骨骼引用核验

两份全身 Prefab 的 bodySpace、双侧上臂、肘和腕引用使用相同的 Prefab local fileID：

| 骨骼 / 节点 | Game03 fileID | Game04 fileID |
| --- | ---: | ---: |
| bodySpace | 5340679517028997579 | 5340679517028997579 |
| leftUpperArm | 2650860204396056613 | 2650860204396056613 |
| rightUpperArm | 3705155824905277347 | 3705155824905277347 |
| leftElbow | 6440400560480819123 | 6440400560480819123 |
| rightElbow | 4285736706879859339 | 4285736706879859339 |
| leftWrist | 2347923834520870819 | 2347923834520870819 |
| rightWrist | 9002159797863455307 | 9002159797863455307 |

Game03 Prefab 位于 Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab；Game04 位于 Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab。两者仍引用同一全身 FBX GUID。当前两处都没有 ElenaNativeRig_L.asset；这只说明没有独立左侧原生手部 Rig Profile 文件，不能据此推定左侧采用右侧解剖轴。

## 已确认差异

1. 全身 Prefab 与 FirstPersonHands.prefab 的 Unity GUID 在两边保持相同，但序列化内容有差异。全身 Prefab 的上臂、肘、腕对象 fileID 一致；FirstPersonHands 的 Game04 副本增加 XRHandsPoseProvider，并将 inputRouter 字段连接到现有 HandInputRouter。后续统一时应按组件职责审查并保留单一输入路由。
2. Game04 Packages/manifest.json 固定使用 upper-limb-core commit 30e9cb9d0f24db24e46d0aa003f8519fa5564829。该提交的包目录 tree 为 0d275c3f714cf369c413ca7b2c6113cdfced71b0；Game03 当前提交的包目录 tree 为 09b8e36dcce39840884ece3a09334006820505b6。两棵 tree 不同：Game04 固定版本包含 UpperLimbRuntime.cs（source-frame lifecycle API），Game03 当前包已移除此文件，并将 package.json 版本从 0.2.0 改为 0.1.0。两个包版本的 API 不可视作一致；B7 统一运行时前需完成接口合并与消费者升级审计。

## 审计结论

底层全身 FBX、左右手 Prefab、右手 GLB 和已存在的 Rig Profile 字节及 GUID 均保持一致；全身 Prefab 中上臂、肘、腕的骨骼对象引用也相同。需要继续统一的是 Prefab 序列化配置以及 Game04 对共享包旧版本的固定依赖。此审计没有修改 Elena 源网格、BindPose、皮肤或原始 GUID。

## B7 后续复核

共享运行时接入提交 37023949e21c21fe203f5584c25c21b2d11a41a0 后，Game03 当前包目录 tree 为 0d275c3f714cf369c413ca7b2c6113cdfced71b0，与 Game04 固定的 commit 30e9cb9d0f24db24e46d0aa003f8519fa5564829 的包目录 tree 完全相同；当前包版本恢复为 0.2.0，UpperLimbRuntime.cs 已纳入共享包。因此本报告审计基线上的包 API 差异已在共享核心中消除，Game04 仍固定旧提交，但包字节相同。

此复核还确认 Game04 的 BilateralUpperLimbController 已调用共享状态机的 TrySubmitJointInputFrame、TryTickInputSilence 和 TryEndInputStream；该消费端在 403fdd11c41265d043bbf1afcd4361f1162c77d9 已接入。两项目 Prefab 序列化差异和腕掌视觉连续性仍是后续工作。Game03 当前共享状态机验证记录见 evidence/B7/shared-core-r1/README.md。
