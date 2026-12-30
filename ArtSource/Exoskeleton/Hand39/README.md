# Hand39 · 手部外骨骼源装配

[原始素材包](Neuralife_B_Exo_Starter_20261229.zip)保留 2026-12-29 交付的全部 9 个文件、校验清单及历史开发说明。当前实现以所在分支的 [B 工作记录](../../../Docs/Integration/ExoOKR/CURRENT.md) 和 [操作卡](../../../Docs/Integration/ExoOKR/B_MANUAL.md) 为准。包内旧文档的分支基线和 P01–P10 编号不能覆盖现行 BBrace 定义。

## 从仓库根目录验证

~~~powershell
python -B ArtSource/Exoskeleton/Hand39/verify_hand39.py
python -B ArtSource/Exoskeleton/Hand39/verify_hand39.py --out ../Hand39-source-20261230
~~~

使用 Python 3 标准库。第一条只检查，第二条复查后释放到一个新目录，拒绝覆盖已有文件夹。可选其他空白路径。ZIP 的 SHA-256 为 `e9d76d8348dde3e621011487131d119f490e8b0012cb35e12218193ae4680d66`。

## 导入和归属

- 先在 Blender 查看 `Model/hand_preview_m.glb`。39 个实例对应 26 个源网格编号，共 156,186 个三角面。`Model/hand_assembly_m.obj` 是同一装配，二选一。二者均使用米，OBJ 变换已烘焙。GLB 节点原点为包围盒中心，关节需按实际轴孔重标。
- `parts.csv` 的区域是初始推断。按 `instance` 关联 `hand_parts.json` 和 GLB，重复件不能按源编号合并。原始装配含手和部分腕臂，不含完整肩肘机构、人体、控制或动画。五种材质用于识别结构。
- 此目录位于 Unity 的 Assets 之外。只将完成标轴、减面和绑定的运行时版本导入预览。分开记录原件、改件与自建件，随衍生几何保留 [MIT 许可原文](LICENSE.txt) 及署名。
- 来源为 [MengyangGao/hand_exoskeleton 的固定版本](https://github.com/MengyangGao/hand_exoskeleton/tree/a5d6a1de1cad0b27d47d62ecb8d4f4c7c4600ad7/mechanics/FDM_3DPrinting) 下的 `_概念总装Assembly.3MF`。源文件校验值及展开方式见包内 README.txt。仅作软件装配参考。
