# E50 写实版 V2 的局部遮蔽和车轮细节

## 数据来源与校验范围

近景沿用提交 `3d60510de42f127a434c796092aea009914dd78c` 的未标定预览模型。基线 GLB 有 12 个网格、71,708 个顶点、97,024 个三角面。Blender 5.2.3 LTS 使用现有 36 个余弦加权 Fibonacci 方向、0.6 mm 起点偏移、240 mm 最大探测距离。用基线 GLB 回烘后对照原 E5V2 文件，71,708 个遮蔽样本逐字节相同。新增绑定信息使用 E5V3 格式。旧文件单独留在交付工作区的 `E50-C-1229/Baseline/E50Cavity-V2.bytes`。在其他机器可以从基线提交取回同一资源。

[关联清单](../../../Design/Wheelchair/E50/E50Cavity.manifest.json)记录了源 GLB、脚本和输出的 SHA-256、实际参数、部件顺序、逐件指纹与全车指纹。全车几何指纹是依次拼接的部件摘要的 SHA-256。各部件使用与 GLB 相同的坐标系、顶点和法线顺序、六种材质分组的三角索引以及从模型根到部件的节点名称和局部变换。车轴外部的世界位姿、与模型分离的地面接触影、运行时车轮转动不参与校验。校验在生成静止模型时执行一次。不同平台的浮点实现若产生不同法线或顶点也会触发回退，应在目标平台复验。

E5V3 文件头依次为四字节 ASCII 标记和小端 32 位部件数。每件依次写入 32 字节几何指纹、32 位顶点数和逐顶点的单字节样本。文件末尾是前面所有字节的 32 字节 SHA-256。它用于检测错配和损坏，不能证明来源。加载先校验全部记录，再整车填充 UV2。资源缺失、旧版、校验失败、截断、多余数据和几何错配都清空整车遮蔽，保留形状、主材质和驾驶逻辑。控制台和屏幕下方给出原因，可通过 `E50Model.CavityLoaded`、`CavityStatus` 和 `GeometryFingerprint` 读取。

## 几何调整后的复验

在项目副本中保留已有资源及其清单，使用有图形设备的 Unity 编辑器。下列 PowerShell 从项目根目录执行，环境变量指向 Unity 和 Blender 可执行文件。也可用编辑器菜单 **Neuralife → E50 → Export preview GLB and PNG** 导出，注意选取本次生成的实际文件。

```powershell
$out = New-Item -ItemType Directory -Path ("BuildOutput/Cavity-" + [guid]::NewGuid())
& $env:UNITY_EDITOR -batchmode -projectPath "$PWD" -executeMethod Neuralife.Wheelchair.Editor.E50ModelExport.Run -e50ExportDir "$out" -logFile "$out/export.log" -quit | Out-Host
& $env:BLENDER -b --factory-startup --python-exit-code 1 -P Design/Wheelchair/E50/bake_cavity.py -- "$out/E50.glb" "$out/E50Cavity.bytes"
Get-FileHash "$out/E50Cavity.bytes"
Get-Content "$out/E50Cavity.manifest.json"
Select-String -Path "$out/export.log" -Pattern 'geometry='
```

1. 核对导出器的 `geometry=` 和新清单的 `geometry_sha256`，核对源文件、脚本及结果摘要。拓扑改变后首次导出会报告旧资源错配，属于预期。保留旧资源副本和上次清单。
2. 仅在指纹与导出一致后，将本轮结果分别放入 `Assets/Neuralife/Wheelchair/Resources/E50Cavity.bytes` 和 `Design/Wheelchair/E50/E50Cavity.manifest.json`。保留资源原有的 `.meta`。重新导入并另选空目录导出，确认 `cavity=ok` 和指纹一致。
3. 在 PlayMode 跑 `E50CavityTests` 和 `IndoorTests.E50WheelDetailAndRepeatedF6Release`。检查同机位近景、透明接触影和转动车轮。脚本拒绝覆盖同名结果文件。

## 远距车轮与释放

基线近景四个轮子共 56,192 个三角面。只在室内场景启用远距切换，主相机中心距模型根达到 5 m 后切入，回到 4 m 内恢复原网格。首次进入远距才生成四个简化网格，复用原 Renderer 和材质。远距保留双排错列滚子和主胎形状，减少胎纹、螺栓和轴承细节，不套用近景的逐顶点遮蔽。没有静态合批或新增碰撞体。座椅、握点、眼位、车轴、轮子和碰撞包络继续使用原有挂点。独立检查与 GLB 导出始终保留近景。

设置 `NEURALIFE_CHAIR_REPORT` 后，重复切车测试输出 `E50Detail.csv`。它在三轮 F6 往返中记录近远三角面、Renderer 数、Unity 估计的网格运行时内存，以及退出后仍存活的模型网格和材质引用。测试显式切换距离并比较变换矩阵和轮子转角。网格内存不能代替显存测量，Renderer 数也不能推算实际批次数。头显双眼、帧预算和高光闪烁需在实际设备复验。
