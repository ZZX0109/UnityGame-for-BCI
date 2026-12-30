# Ara 3D Gen 人物候选与同场对比

这里保留参数、核验和渲染脚本。四名成年角色是形体、面部和服装方案的参照物。H02 正式资产另行制作。不要将 Ara 的候选 FBX 接入原 LL01 场景或直接用于 PICO 验收。

选型理由、各套网格与应用限制见[人物选型与使用边界](Suitability.md)。

## 来源与边界

- [Ara 3D Gen 0.34.0 的 npm 记录](https://registry.npmjs.org/ara3d/0.34.0) 对应提交 `860062a710b096785cf5077000e9c61dfe62ff05`。[程序为 MIT，许可页末另述生成角色的使用权](https://github.com/olatunde85/3d-gen/blob/860062a710b096785cf5077000e9c61dfe62ff05/LICENSE)。
- [CLI 数据包 eb83ce99dc8f](https://github.com/olatunde85/3d-gen/releases/download/cli-data/ara3d-data-eb83ce99dc8f.zip) 的 `LICENSE.txt` 指明 MakeHuman 人体、目标形态、皮肤、眼、眉、睫毛、头发与代理网格适用 CC0 1.0。见[上游资产说明](https://github.com/olatunde85/3d-gen/blob/860062a710b096785cf5077000e9c61dfe62ff05/scripts/ASSETS_LICENSE.txt)。按包内许可原文核对，不把工具许可证套用于素材。
- 所选上衣、短裤、纹样、法线与皮肤细节通过 CLI 生成功能得到。按上游导出条款记录。未引入额外素材包、第三方服装库、动画片段或音乐。数据包内动捕另有条款，所以保持 `--no-animations`。
- `provenance.py` 读取每个 GLB 的二进制图像，核对 CC0 原始贴图、基础模型和代理文件的散列，区分程序输出，记录每套服饰、头发、材质槽、纹理用途和参数变更。原始工具、缓存、角色和高分辨率图片只保留在仓库外的工作目录。

## 四套参数

| 名称 | 年龄参数 | 独立形态重点 | 头发 | 服饰 |
| --- | --- | --- | --- | --- |
| F1 | 30 | 椭圆面、颊部、下颌、髋宽、小腿 | ponytail01 | oversized_tee、resort_shorts |
| F2 | 41 | 圆面、额头、耳垂、眼周、骨盆深度 | toigo_blunt_bob | tank_top、resort_shorts |
| M1 | 35 | 颧骨、下颌、颈宽、肩带、胸廓 | short02 | oversized_tee、resort_shorts |
| M2 | 29 | 下巴、鼻底、唇峰、背阔肌、腿长 | short04 | tank_top、resort_shorts |

## 复建

验证环境采用 Windows、Node 24、Python 3.10+ 和 Blender 5.2.3 LTS。PowerShell 从独立 H02 项目根目录运行。将 `$review` 指向新建的仓库外目录，避免改写已交付样本。首次导出需要连接上游下载数据。使用 [CLI](https://ara3dgen.com/docs/cli/) 的默认本地计算模式，关闭遥测。

~~~powershell
$review = Join-Path (Split-Path -Parent (Get-Location).Path) "H02-Ara-reproduction"
if (Test-Path -LiteralPath $review) { throw "选择新的复建目录" }
$stage = Join-Path $review "Ara"
$script = (Resolve-Path "Tools/H02/Ara").Path
$blender = "D:/SoftwareManagement/apps/Blender/blender.exe"
$env:ARA3D_TELEMETRY = "0"
$env:ARA3D_CACHE = Join-Path $review "cache"
python -B "$script/recipes.py" "$stage/recipes"
New-Item -ItemType Directory -Path "$stage/fbx" | Out-Null
foreach ($name in "Ara_F1", "Ara_F2", "Ara_M1", "Ara_M2") {
    npx.cmd -y ara3d@0.34.0 export --params "$stage/recipes/$name.json" --detail high --formats glb,fbx --no-animations --out "$review/export"
    if ($LASTEXITCODE) { throw $name }
    Copy-Item -LiteralPath "$review/export/$name.glb" -Destination "$stage/"
    Copy-Item -LiteralPath "$review/export/$name.fbx" -Destination "$stage/fbx/"
}
python -B "$script/separate.py" "$stage"
& $blender --background --factory-startup --disable-autoexec -t 4 --python-exit-code 29 --python "$script/verify_exports.py" -- "$stage"
if ($LASTEXITCODE) { throw "Blender 回读失败" }
$cache = Join-Path $env:ARA3D_CACHE "eb83ce99dc8f"
Copy-Item -LiteralPath "$cache/LICENSE.txt" -Destination "$stage/Data-License.txt"
Invoke-WebRequest -Uri "https://raw.githubusercontent.com/olatunde85/3d-gen/860062a710b096785cf5077000e9c61dfe62ff05/LICENSE" -OutFile "$stage/Generator-License.txt"
python -B "$script/provenance.py" "$stage" "$cache"
~~~

`separate.py` 针对此版本的 GLB 结构，核对人体、上衣、短裤和头发的索引分离后，将原始 draw groups 分成九个可编辑节点。它保留二进制缓冲区、骨架、权重及有效形变，移除完全没有对应顶点变化的空形变集。可比较 `meshes.json`、`reimport.json` 与 `provenance.json`。重复导出 FBX 时文件头时间戳会变。Blender 回读 FBX 缺少 GLB 内的 `skin_roughness.png`，比较时采用原始 GLB。形态键名称相同仅证明接口存在。

## 统一镜头

将本次生成且穿着完整的 `Female.blend` 与 `Male.blend` 放在 `$review/source`。原 LL01 的 `ArtSource/UnifiedHuman/Iris.blend`、`Atlas.blend` 保持只读。比较器使用临时场景，核对各自上下装、保留 H02 身体遮罩、将所有形态键数值归零。旧版显示材质的颜色和粗糙度仅在临时副本中同步给渲染着色器，避免 Cycles 使用默认白色。中性光环境、正交相机、AgX 和曝光一致。全身保持真实比例并按最低点对齐，脸部按双眼中心对齐，保留各自静止姿态。

~~~powershell
foreach ($sex in "Female", "Male") {
    & $blender --background --factory-startup --disable-autoexec -t 4 --python-exit-code 29 --python "$script/compare.py" -- "$review" $sex front --full-body-series --samples 24
    if ($LASTEXITCODE) { throw "$sex 全身渲染失败" }
    & $blender --background --factory-startup --disable-autoexec -t 4 --python-exit-code 29 --python "$script/compare.py" -- "$review" $sex face --samples 24
    if ($LASTEXITCODE) { throw "$sex 面部渲染失败" }
}
python -B "$script/verify_comparisons.py" "$review"
~~~

默认优先尝试 OptiX 或 CUDA。可追加 `--cpu`。正式图片与同名 JSON 进入 `Ara/comparison`。每张记录灯光、相机、源文件及输出散列。追加 `--draft` 时输出到 `Ara/preview`。这一阶段只比较固定姿态的外观和输入数据，运动质量、穿模、Unity 回归以及设备帧时须分别测试。

检查此次留档时，在渲染脚本和核验脚本的末尾一致追加 `--round 7`，读取 `round7` 并输出或核查 `Ara/comparison7`。上一轮用 `--round 6`，读取 `round6` 和早期的 `Ara/comparison`。无需重新渲染即可只读核验已有图片。

~~~powershell
python -B "$script/verify_comparisons.py" "$review" --round 6
python -B "$script/verify_comparisons.py" "$review" --round 7
~~~
