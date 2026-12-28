# ZRH300 手套几何标定

## 两个独立版本

图片拟合基线来自 [r2/glove · d75ab368](https://github.com/ZZX0109/UnityGame-for-BCI/tree/d75ab368856101cc1589ee74f6ab4e556090281a/Tools/Glove)。本目录复用 fabric.py，默认参数生成 ReferenceFit.blend。现有 Unity 图片拟合网格保持不变。

[ZRH300.measurements.json](ZRH300.measurements.json) 是独立的实物几何表。所有未知尺寸和标尺留空。每只手、每个尺码和每次修订使用单独的副本。当前没有经过批准的实物尺寸，实测版待核。工具只读手工填写的本地尺寸表和既有 Elena 适配表面，不接入设备。预设手指弯曲、传感器读数和真实压力互相独立，后两项 unavailable。

## 实物录入

将空表复制到项目外的受控目录。请先核对资料授权，使用匿名来源编号 source_ref、审批记录编号 approval_ref、手侧 side（left 或 right）和尺码 size。实际量具记录用 manual_dimensions，软件样例只用 synthetic_fixture。工具仅检查字段，无法核验审批真实性。视图编号仅用于索引外部图像，图像及原始测量资料保留在受控目录。

每个视图分别记录同平面标尺的已知长度 ruler_mm 和对应像素跨度 ruler_px。工具导出 mm_per_pixel 供人工复核。采用正交视角且物体与标尺共面时，可按像素跨度乘标尺比例复核长度。不同深度、斜拍或存在透视畸变的尺寸请用实物量具核准。

| 视图与标尺 | 记录项目，长度单位 mm | 适配规则 |
|---|---|---|
| 手背 dorsal | 各指近端背部气动条宽 rail_width_mm、外壳名义宽 housing_width_mm | 按拇、食、中、无名、小指顺序写入 fingerWidth。外壳宽对应原脚本 palmWidth |
| 掌侧 palmar | 掌宽 palm_width_mm、各指根部至指端 length_mm、腕带前后宽 width_mm | 掌宽和指长留作贴合核查。腕带宽对应 cuffWidth |
| 侧面 side | 各指气动条同一截面的厚度 rail_thickness_mm、管径 diameter_mm | 各指独立写入 railHeights，优先于默认共用厚度。管径对应 hoseDiameter |
| 三视图配准 | 腕带远端边缘 distal_edge_y_mm，出线口中心 outlet_xyz_mm | 前者定位腕带，后者平移参考管线，保留原路径形状 |

坐标按 GloveLoom 的 Elena 腕部适配空间填写。原点是配准后的腕部坐标原点，X 负向朝拇指，Y 正向朝指尖，Z 正向朝手背。两手各自量取并转换至这一约定，左手在 Blender 右手母版坐标下输入，左侧回绑时再镜像。不要将某侧测量套用到另一侧。腕带 Y 与出线口坐标可为负，其余尺寸和标尺必须有限且大于零。

## 生成独立候选

在 PowerShell 中从项目根目录执行。示例将新目录放在可写的受控位置。由授权人员提供本地路径，执行前先设置 ZRH300_FORM、ZRH300_NEW_DIR 和 ELENA_RIGHT_FIT。后者是 r2/glove 分支 GloveLoom 导出的 right.fit。仅核对尺寸和生成参数时可以省略 --surface。

```powershell
python -B Tools/Glove/calibrate.py "$env:ZRH300_FORM" "$env:ZRH300_NEW_DIR" --surface "$env:ELENA_RIGHT_FIT"
if ($LASTEXITCODE -eq 0) {
    blender -b --factory-startup --python-exit-code 1 -P Tools/Glove/fabric.py -- "$env:ZRH300_NEW_DIR"
}
```

空值、字段重复或缺失、错误单位、无效标尺、缺失来源和已存在的目标目录都会使录入命令返回 2。成功返回 0，输出人工复核记录 calibration.json、拟合参数 fit.json 及可选的 right.fit 副本。Blender 生成 CandidateFit.blend、parameters.json 和 shell.bin。候选文件集中保存在新目录，原始拍摄资料、实测表与拟合结果不得随项目发布。

人工复核掌宽、指长、外壳边界、出线走向和左右镜像。检查各指伸展、半握、握持时的间隙、穿模和材料厚度。该流程保持 Elena 骨长及蒙皮不变，调节的是外部件轮廓。候选未复核时禁止在原项目执行 Generate wearable pair，该菜单会改写已有网格。若需离线检查回绑，请在隔离副本内完成并保留母版。回退时恢复使用基线资源即可。

## 本轮验证

- PASS。基于 r2/rh5 29f4d3bc 与 r2/glove d75ab368，执行 `python -B -m unittest discover -s Tools/Glove -p 'test_calibrate.py' -v`，3/3 通过。检查逐指顺序、错量纲、非有限值、缺测、输出隔离。空白模板 CLI 返回 2，未生成候选。
- PASS。用既有 Elena right.fit（SHA-256 `7a5ea680d2f8c1ade8d9780ee762491c9a3bb40f3649037302a6cef4548ceeab`）和 Blender 5.2.3，在独立目录用上下游 fabric.py 各重建一次。无 fit.json 时，参数与网格逐字节一致。shell.bin SHA-256 均为 `a9de3248103a8dcb3c02ceb730e878b475aa2fddd793d95ecd344390fcdc01c5`。
- PASS。合成夹具由 `python -B -c "import sys,json; sys.path.insert(0,'Tools/Glove'); import test_calibrate as t; print(json.dumps(t.fixture()))"` 输出。将输出保存为 UTF-8 JSON 后按上文准备候选。新网格 SHA-256 为 `913b61919c115517dc6a974c21d2c3b0e78975db63552c473dfe02ba06c5466b`。30,325 个顶点中 5,687 个位置发生变化，53,843 个三角形索引连接一致，全部权重有限且归一化。无名指条宽厚不变，作为对照，其网格顶点未移动。
- BLOCKED。没有实物尺寸表、审批或标尺照片。NOT RUN。实测候选的佩戴贴合、三姿态穿模和设备反馈。合成几何不构成实物等效证明。

## 原图片基线来源和署名

Elena 适配版，2026-12-18。没有可核验的厂家 CAD、尺码数据或公司实物标尺照。请将后续实测母版与本派生版分开保存。模型没有设备功能或内部气路含义。

- 外轮廓、白色五指和深色腕部参考[希润 ZRH 300 整机](https://officialwebsite-1386440470.cos.ap-shanghai.myqcloud.com/uploads/2026/05/image/cp2.6.png)。
- 白色圆头结构、橙色嵌件、管线与露掌织物分别参考[同品牌手背](https://officialwebsite-1386440470.cos.ap-shanghai.myqcloud.com/uploads/2026/11/05/glove.jpg)和[掌侧](https://officialwebsite-1386440470.cos.ap-shanghai.myqcloud.com/uploads/2026/06/04/4f085c88f9554719.png)。两图型号未确认。CN115778758A、CN115844686A 仅供理解弯曲结构。无原图贴图、专利图或第三方 CAD 打包。
- 右手分件为作者源，Unity 左手以镜像顶点和反转绕序单独绑定。左右相同、管尾走向、搭扣、缝边和开口轮廓均为推定。管线随腕，未模拟管内压力、重力摆动或泵连接。Blender 图层用基础色，点纹和编织由 Unity shader 绘制。
- 所有长度为按 Elena 比例拟合的毫米数。fabric.py 的 P 定义指背长度比例、外壳名义宽、五指宽和隆起、末端缩进、掌心裁片开口、掌带宽、腕带宽、管径、贴肤偏移与橙色细节。cloth 为渲染偏移。修改 fit.json 会覆盖同名参数，不能用它改变手指骨长。需校准时先量整长、掌宽、五指长度、白条宽厚和壳体长宽厚，再量掌带、腕带、掌孔与管径。
- 手套织物裁剪、偏移及权重改编自 [Rigged hand · Elena FF](https://sketchfab.com/3d-models/rigged-hand-eae97cc2a742413cb5338ab942b12c1e)，新增手背柔性件、绑带和管线。派生模型沿用 [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)。程序代码许可独立。
