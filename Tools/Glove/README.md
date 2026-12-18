# 据官网图制作，尺寸待实测

Elena 适配版，2026-12-18。没有可核验的厂家 CAD、尺码数据或公司实物标尺照。请将后续实测母版与本派生版分开保存。模型没有设备功能或内部气路含义。

- 外轮廓、白色五指和深色腕部参考[希润 ZRH 300 整机](https://officialwebsite-1386440470.cos.ap-shanghai.myqcloud.com/uploads/2026/05/image/cp2.6.png)。
- 白色圆头结构、橙色嵌件、管线与露掌织物分别参考[同品牌手背](https://officialwebsite-1386440470.cos.ap-shanghai.myqcloud.com/uploads/2026/11/05/glove.jpg)和[掌侧](https://officialwebsite-1386440470.cos.ap-shanghai.myqcloud.com/uploads/2026/06/04/4f085c88f9554719.png)。两图型号未确认。CN115778758A、CN115844686A 仅供理解弯曲结构。无原图贴图、专利图或第三方 CAD 打包。
- 右手分件为作者源，Unity 左手以镜像顶点和反转绕序单独绑定。左右相同、管尾走向、搭扣、缝边和开口轮廓均为推定。管线随腕，未模拟管内压力、重力摆动或泵连接。Blender 图层用基础色，点纹和编织由 Unity shader 绘制。
- 所有长度为按 Elena 比例拟合的毫米数。fabric.py 的 P 定义指背长度比例、外壳名义宽、五指宽和隆起、末端缩进、掌心裁片开口、掌带宽、腕带宽、管径、贴肤偏移与橙色细节。cloth 为渲染偏移。修改 fit.json 会覆盖同名参数，不能用它改变手指骨长。需校准时先量整长、掌宽、五指长度、白条宽厚和壳体长宽厚，再量掌带、腕带、掌孔与管径。
- 手套织物裁剪、偏移及权重改编自 [Rigged hand · Elena FF](https://sketchfab.com/3d-models/rigged-hand-eae97cc2a742413cb5338ab942b12c1e)，新增手背柔性件、绑带和管线。派生模型沿用 [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)。程序代码许可独立。

## 重建

1. 项目根目录启动 Unity 2022.3.62f3c1。在 Neuralife → Rehab Glove 菜单执行 Export Elena fitting surface，导出 Library/Wearable/right.fit。
2. 根目录运行 `blender -b --factory-startup --python-exit-code 1 -P Tools/Glove/fabric.py -- Library/Wearable`，输出 ReferenceFit.blend、parameters.json 及 shell.bin。可先放入 Library/Wearable/fit.json。每次参数重建前另存手工编辑文件。
3. 保留物体 swatch、digit 与 Elena_XX 顶点组。已另存的编辑稿可直接运行 `blender -b Edited.blend --python-exit-code 1 -P Tools/Glove/fabric.py -- Library/Wearable export`，仅重新导出 shell.bin。
4. Unity 同一菜单执行 Generate wearable pair。原 Prefab 和资源 GUID 保持不变。若更换 Elena 骨骼顺序，须先重新核对映射和镜像。