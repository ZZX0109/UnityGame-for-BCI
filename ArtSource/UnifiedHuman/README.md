# 统一工程人体模型源文件

在隔离的工作副本运行，导出会替换模型与贴图。保留 Atlas.blend、Iris.blend 作为输入。AtlasMotion.blend、IrisMotion.blend 为可编辑的运动服与科技白模型。Blender Studio Human Base Meshes 1.4.1 素材包需另备。脸部贴图已改为共享目录 Assets/Resources/Motion。第三个参数可选择同一副本输出轮椅人物。

~~~powershell
blender -b --factory-startup -P ArtSource/UnifiedHuman/studio_motion.py -- <human_base_meshes_bundle.blend> <统一工程副本根目录>
blender -b --factory-startup -P Design/Wheelchair/Orbit/training_band.py -- <统一工程副本根目录>
~~~

以下是上游建模过程、来源及旧版菜单记录。运行入口以统一工程 Dashboard 为准。

# LL01 · 统一人体开发交接

## Studio Motion 本地预览

Unity 菜单 Neuralife/LL01/Preview motion models。默认科技白。运动服版保留有五官的实验头模。下方原始说明与测试结果仅适用于基线。

原有 MakeHuman HM08 蒙皮配合 [Blender Studio Human Base Meshes 1.4.1](https://download.blender.org/demo/asset-bundles/human-base-meshes/) 的 GEO-body_male_realistic 和 GEO-body_female_realistic 头颈网格，均为 CC0 基础资产。科技白头部另按截面建模。可编辑文件为 AtlasMotion.blend 和 IrisMotion.blend。Form 与 Portrait / Gaze 两组互斥，编辑时隐藏另一组。

在工程根目录以 Blender 后台运行 studio_motion.py，双短横线后传入 human_base_meshes_bundle.blend 的路径，可追加轮椅工程根路径输出 Rider 版。随后执行 Neuralife/LL01/Rebuild bound avatars。轮椅版另需共用材质、脸部贴图、SatinStudy.shader 和对应 meta。保留 Elena 的驾驶控制。已做编辑器外观复查，尚未覆盖动态回归、设备测试。

基线 `origin/r3/b-desktop-1710` @ `6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5`，分支 `feature/unified-human-ll01-20261224`。Unity 2022.3.62f3c1，Built-in。使用 `Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/NeuralifeLowerLimbLab.unity`，HandTaskShelf 的 LL01 场景路径和控制器类型不变。原本机 LL01 独立演示基于 4e3dc902。请 Codex 复核后整合。

[新旧对照与视角索引](Evidence/compare.jpg) · [原始动作记录](Evidence/motion.csv) · [桌面帧时间](Evidence/performance.txt) · [三套骨架和权重统计](Bones.csv)

在场景中播放，选择 Atlas、Iris 或旧版。科技白、运动服、解剖调试对应两个新模型。1/2/3 切换 FK、足部 IK 与跑台步态。坐姿、深蹲可拖进度，坐站回放从坐姿起身。Tab 骨架、Home 复位。控制面板底部调身高与腿长比，切换体型或重新标定会回到站姿。两套可编辑源为本目录 Atlas.blend、Iris.blend。对应 FBX、Prefab 和材质在场景同级 Models/。服装用共享蒙皮的切分面制作，减少分层穿插，短发和布料为颜色材质。无外置贴图或动态衣料。贴身体型为实时简化风格，未做照片级人像。

![LL01](Evidence/compare.jpg)

## 输入和映射

`LowerLimbLab.InputSource` 可接 `IBodySource.TrySample`（时间秒，BodyCommand 为双侧七轴角度、骨盆平移 m、骨盆与躯干旋转 °）。无有效数据复位；清空 InputSource 回到面板控制。`HumanSkin` 暴露骨盆、脊柱、头及双腕挂点，两组 LegBinding 由 Prefab 直接序列化；后续轮椅、BCI、上肢控制适配器从此接入。`SkinSoles` 通过 `ISoleProbe` 输出左右足底世界最低点；逐点用绑定矩阵加权，包含前掌。地面为世界 y=0。腿部重叠采用离散球近似。自由 FK 允许越过地面以便调试；IK、姿态预设保持支撑。非物理地反力或全身三角形碰撞求解。

|语义|两侧骨（_l / _r）|LL01 正方向、相对站姿范围|OpenSim 参考|
|---|---|---|---|
|骨盆/躯干|Root → pelvis → spine_01 → spine_02 → spine_03|世界平移，骨盆前倾，躯干相对骨盆前屈|pelvis、lumbar|
|髋|pelvis → thigh|屈曲 −25…115，外展 −20…45，外旋 −35…45|hip_flexion、hip_adduction、hip_rotation|
|膝|thigh → calf|屈曲 0…130|knee_angle，Gait2392 屈曲为负|
|踝/足|calf → foot|背屈 −45…25，内翻 −18…30|ankle_angle、subtalar_angle|
|前掌|foot → ball|背伸 −20…55，整组控制|mtp_angle|

原 LegChain.Forward、Inverse、RequiredDrop 和跑台 Step 计算沿用。Unity 站姿 X 横向、Y 向上、Z 向前；髋外展绕左右带符号 Z，屈曲绕 −X，轴旋绕大腿长轴，膝绕随动 X，踝背屈和前掌绕随动 −X，内翻使用左右镜像 Z。Bones.csv 为 Blender Z 向上源坐标、局部四元数 WXYZ、非零影响顶点数及最大权重，含旧模型配件，非 Unity 拆缝后的顶点数。三者均 53 骨、Generic、无 Humanoid 重定向。Atlas/Iris 站姿膝实际夹角约 6.85°/7.45°，不能把 FK 零指令当成临床零度。IK 是原两段解析解，有可达距离及膝弯曲限制，未对各轴施加完整临床约束。

已解析 [OpenSim Gait2392](https://github.com/opensim-org/opensim-models/blob/d9b05d470b1a481c222372c85b75772faf8f7792/Models/Gait2392_Simbody/gait2392_thelen2003muscle.osim) 的 CustomJoint、TransformAxis、Coordinate（Thelen、Seth、Anderson、Delp 等）。右踝轴约 (−.105,−.174,.979)，距下轴 (.787,.605,−.121)，与 LL01 的简化正交轴及旋转顺序不同；临床使用前需标定关节中心、坐标系、正负号和膝平移。模型许可未单独确认，未再分发模型或几何。

## 来源与依赖

旧版仓库制作提交署名 Neuralife Dev。旧 `Assets/VirtualHand/Models/FullBody/neutral_adult_avatar.fbx` SHA256 前缀 96f985bc1e4597f4，与 `ArtSource/Avatar/generated/neutral_adult_rev2_20261120/` 的 FBX 同源，该目录含原 Blend、制作脚本、avatar_manifest.json。Generated/ 和 Textures/ 在旧 FBX 同级。`Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab`、`Assets/VirtualHand/Experiments/UpperLimbCore/UpperLimbBareArmLabRig.prefab` 及 LL01 直接引用其 GUID。旧版对照仍在原场景，单独依赖 cloth_shoes 和 fisherman_sweater；共享模型和其他模块未替换。

- 新资产由 [MPFB2 v2.0.18](https://github.com/makehumancommunity/mpfb2/archive/refs/tags/v2.0.18.zip) 生成，维护者 Joel Palmius。工具代码 GPL-3.0-or-later，未嵌入播放器。HM08 和 low-poly 眼睛文件头署名 Data Collection AB、Joel Palmius、Jonas Hauquier，2020-09 CC0；game_engine 权重 JSON 标明 CC0。新运动服、发型、眼部和肤色材质在 build.py 和 Unity 编辑器中生成，未引用第三方皮肤、服装、眉毛、头发或鞋贴图。
- [MakeHuman base.obj](https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/data/3dobjs/base.obj) 已导入 Blender，19158 点含辅助体，SHA256 8e761e6624b8f54536409135d1636da63b32486a90d4897f84e121d144f6fb4c，与仓库历史记录相同。[资产许可](https://github.com/makehumancommunity/makehuman/blob/master/LICENSE.ASSETS.md)。[系统眼睛包](https://files.makehumancommunity.org/asset_packs/makehuman_system_assets/makehuman_system_assets_cc0.zip)。
- 旧资产清单：MRT 的 blunt_bob、fisherman_sweater、mj_cloth_shoes，Mindfront 的 eyebrows_01、Cortu Johnstone 的 cargo_pants 描述文件标明 CC0。旧 [skins02](https://files.makehumancommunity.org/asset_packs/skins02/skins02_cc0.zip) 的 toigo_light_skin_male_bronze 只有包级 CC0，描述文件缺作者；旧服装原始逐件下载地址和全部派生 PNG 的独立声明未确认，详见旧 manifest。旧对照包不作为单独的第三方资源再发行许可证明。
- [Blender Studio 和社区 Human Base Meshes v1.4.1](https://download.blender.org/demo/asset-bundles/human-base-meshes/human-base-meshes-bundle-v1.4.1.zip)，CC0，实际打开 realistic 男女体各 10582 点、0 顶点组，文件中无 Armature。需要另行绑定。
- [Quaternius Universal Base Characters](https://quaternius.com/packs/universalbasecharacters.html) 专页标 CC0，Standard 与付费 Source 内容不同。官方 itch 下载超时，改为校验并导入 [公开转换的 Standard Superhero Male 样本](https://github.com/programasweights/avatar/blob/main/ASSETS.md)，GLB SHA-256 `d6f3b64cab629f6ddca9ba063811aeffd3663a8a4e49ade47cd9505dc2bbd70f`，Blender 实测身体 7281 点、65 骨。体型和原 LL01 绑定均需调整。未分发该样本、附加头发、贴图或付费内容。

## 重建与测试

从工程根执行 `blender -b --factory-startup -P ArtSource/UnifiedHuman/build.py -- <avatar-resources>`；该目录需有 `mpfb2_v2.0.18/mpfb2-2.0.18/src` 与 `system-assets-cc0-fresh-20261120/eyes/low-poly`。Unity 菜单 Neuralife/LL01/Rebuild bound avatars，检查场景 atlas/iris 引用。命令行 `-batchmode -quit -buildTarget Win64 -executeMethod Neuralife.VirtualHand.Editor.UnifiedHumanBuild.Build`，Android 同入口换目标。LL01_OUTPUT 指定输出目录。桌面 `LL01.exe -screen-fullscreen 0 -screen-width 1216 -screen-height 880 -llStudy <新目录>` 运行截图和数值采样。Android 包 com.neuralife.ll01.human1224，Intent 布尔 llBenchmark=true 自动执行步态帧时间采样，默认展示站姿；桌面交互面板不在头显内显示。

Windows 1216×880 D3D11 RTX 4060，桌面 OpenXR 运行时不可用，实际为非 XR。90 帧预热后 360 帧步态，隐藏 UI、关闭垂直同步，Unity 帧间隔均值 0.601 ms、P95 0.764 ms。非 GPU 单独耗时或显示器刷新率。两套体型各 16 组×61 帧。站立、坐姿、抬腿、屈伸膝、踝足活动、深蹲、步行、坐站、IK、比例标定、输入与失效复位的支撑足竖直误差和 IK 误差记录最大 0.001 mm；最大单步大腿转动 5.39°，膝相对旋转与指令差小于 0.2°。强制跖屈反例分别穿入 95.155/87.875 mm；交叉反例触发 30/31 帧预警。限位反例仍允许自由 FK 穿地。坐姿未加座椅支撑物。截图未见明显断肢，极限屈曲软组织、自交、足底平面内漂移、交互手感及长时头显表现需复核；采样统计不等于临床验收。


## PICO A8110 · 设备记录

独立包 `com.neuralife.ll01.human1224`，版本 1.0 (1)，ARM64，OpenGLES3 + Linear。SHA-256 `8d60fd9dfa78c48cda3bc432874679884c040d9f002d03314cff37fc0d54feb3`。构建通过；本次未获取有效双眼性能记录。请保持设备唤醒、佩戴并确认应用获得焦点，以 llBenchmark=true 冷启动后读取应用 files/performance.txt；需 active=True 且眼缓冲非零。
