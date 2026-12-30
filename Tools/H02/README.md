# LL01-H02 · 数字人体与全身运动

[第七版验收记录](Evidence/Report.md) · [连续动作视频](Evidence/film7/H02.mp4) · [女性候选](Evidence/Ara/comparison7/Female-front.png) · [男性候选](Evidence/Ara/comparison7/Male-front.png) · [骨骼及轴](Evidence/audit7/joints.csv) · [来源和散列](Sources.json)

本分支从 f4c68351 建立。运行代码与资产位于 fe870bd6。原 LL01 场景、Atlas、Iris、旧版蒙皮和原始证据沿用基线。第七版可供人工复核，几何交叉仍待处理，实际头显性能和视觉验收未完成。

![第七版运动画面](Evidence/film7/vframe.png)

## 运行与查看

1. 用 Unity 2022.3.62f3c1 打开工程。选择 **Neuralife → LL01 → H02 → Open studio**，或打开 [H02Studio](../../Assets/LL01H02/H02Studio.unity) 后 Play。Unity Hub 无需导入 Blender 源文件。角色在运行时实例化。
2. 进入动作序列，按空格播放，右键旋转、滚轮缩放，Tab 隐藏控制台，Home 复位。切换男女、动作、观察点、三种光照或 LOD。七轴与标定见[操作卡](Avatar.md)。程序不触发实体运动。
3. 将仓库检出到本地后，用浏览器打开 [Evidence/index.html](Evidence/index.html)，可按动作跳转视频、对照 78 张 Unity 图和两套 Blender 近景。Windows 程序与 APK 保留在本机交付区，未随仓库分发。
4. Windows 仅构建独立 H02Studio 场景，批处理入口为 Neuralife.LowerLimb.Editor.H02Build.Windows，附加 -h02Output 和新绝对目录。Android 使用[隔离构建与采样指南](Perf/README.md)。[调试 APK 审查](Evidence/PICO/Device.md)包含包哈希、权限与未测项。

## 依赖与可编辑边界

| 项目 | 原 LL01 | H02 |
|---|---|---|
| 美术源 | [MPFB2 旧版](../../ArtSource/UnifiedHuman/README.md)与既有美术授权记录 | [女](../../ArtSource/H02/Female.blend) / [男](../../ArtSource/H02/Male.blend)可独立打开，13 张用图打包。显示叠加层可编辑骨架，Mask 可查看完整身体。审批画面保持训练服 |
| 导入 | LowerBody/Models 下的对应资源按原样保留 | [两份 FBX](../../Assets/LL01H02/Models)各包含三档网格、原层级 52 骨和形态。四件网格各自绑定，导入 4 权重。另有 [25 张图](../../Assets/LL01H02/Textures)和[着色器](../../Assets/LL01H02/Shaders) |
| 预制体 | Atlas / Iris 继续使用原场景 | [女](../../Assets/LL01H02/Prefabs/Female.prefab) / [男](../../Assets/LL01H02/Prefabs/Male.prefab)，各自有 LODGroup、原生骨架与 AvatarRigAdapter |
| 运动 | LegChain、HumanPosture、HumanSkin、HumanStudy、IBodySource、ISoleProbe、FK、IK 和比例标定 | [映射适配器](../../Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/H02/AvatarRigAdapter.cs)把代理链结果映入原骨架。七轴分别为髋三个、膝一个、踝足两个及前掌一个。头、肩、肘、腕由上身参数驱动 |
| 改动 | [限位回归](Baseline.md)保留原始 motion.csv | Forward 保存请求、应用角和位掩码。HumanStudy 扩展记录。HumanSkin 增加绑定入口，跑台轨迹抽为共用函数。未改变关节旋转顺序、骨长约束或两段 IK |
| 检查 | 旧模型 32 组原始记录和双侧重放 | [脚底](Evidence/audit7/h02-summary.csv) · [跨 LOD](Lod.md) · [拓扑](Evidence/geo7Sight/topology.csv) · [相交](Evidence/geo7Sight/summary.csv) · [测试](Evidence/tests.csv) |

## 选型与许可

H02 采用 [Vitruvian 指定版本的 CC0 人体库](https://github.com/Upliner/CharMorph-Vitruvian/blob/c252d1fc7f00ba59d87b66b3d32fa3471fc6ee44/config.yaml)，保留与形态匹配的原骨架拓扑和表情变形，按各自的体型重新计算关节静息中心。使用其专用 L1、L2、L3 数据和 Mixamo 命名的骨架文件，未导入外部动画。四块 4K UDIM 输入按通道合并成 2K 人体图集，法线和近似腔隙遮蔽来自高度，皮肤散射为实时近似。训练服、包边、布纹、发片、曲线发丝、虹膜与眉睫由项目脚本生成。

[选型报告](Ara/Suitability.md)说明四名 [Ara 3D Gen](https://github.com/olatunde85/3d-gen) 候选、旧版、Blender Studio 人体基网、Charbaby 与 OpenSim 的使用边界。Ara FBX 回读丢失粗糙度链接，造型比较使用原始 GLB。详细[候选来源](Evidence/Ara/provenance.json)与[复现步骤](Ara/README.md)单列。Blender 只作为制作工具。未将 GPL 工具代码、数据库原件、动作库或实拍 HDRI 放入运行工程。新增项目作品未代项目方重授许可。

## 再生成与核对

从项目根目录运行。输入在仓库外，四个脚本依次核对 70 个原始文件、重烘贴图、生成预发布模型、清理路径。贴图步骤会覆盖本工作树 H02 同名图，交付文件已齐备，复现实验可使用新工作树。可编辑文件的保存时间、FBX 标识和自动减面在不同版本间可能变化。

~~~powershell
$raw = "../LL01-H02-Sources/raw"
$dst = "../LL01-H02-Evidence/rebuild"
$blender = "blender"
python ArtSource/H02/fetch.py $raw
python ArtSource/H02/fetch.py $raw --verify
& $blender -b --factory-startup --python-exit-code 2 -P ArtSource/H02/textures.py -- $raw
foreach ($sex in "Female","Male") {
    & $blender -b --factory-startup --python-exit-code 2 -P ArtSource/H02/build.py -- $raw $sex $dst
    & $blender -b --factory-startup --python-exit-code 2 -P ArtSource/H02/portable_source.py -- "$dst/$sex.blend" "$dst/$sex-Portable.blend"
    python ArtSource/H02/portable_fbx.py "$dst/Models/$sex.fbx"
}
~~~

使用 Blender 5.2.3 LTS、Python 3.12。复核后再将便携版以原名置于 ArtSource/H02，将 FBX 放入 Assets/LL01H02/Models。Unity 菜单选择 Rebuild prefabs and studio。首次交付比较图与 Blender 审查使用路径清理前的第七版，前后文件散列和几何一致性见 [Sources.json](Sources.json)。

[Unity 批处理](Avatar.md)生成 audit7、surface7，随后在新目录运行 [audit_geo.py](../../ArtSource/H02/audit_geo.py) 并传 --source、--surface、--sightlines、--out。EditMode 和 PlayMode 的测试筛选器为 Neuralife.LowerLimb.H02.Tests。PlayMode 传 -llH02Evidence 与全新输出目录后，可用 python Tools/H02/check_baseline.py 加该目录独立检查 32 组旧记录。
