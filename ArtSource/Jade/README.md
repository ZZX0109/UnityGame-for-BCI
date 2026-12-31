# LL01-H02 · Jade 06A 高马尾

[正侧面渲染](Review/Jade06-pair.png) · [A 设计参考](Review/Design-A.png) · [白模](Review/Clay/Jade06-pair.png) · [斜侧面](Review/Jade06-angle.png) · [背面](Review/Jade06-rear.png) · [全身](Review/Jade06-full.png)

![Jade 06A 的 Blender 正面与侧面渲染](Review/Jade06-pair.png)

## 查看和编辑

下载本分支的 [Jade-06A.blend](Review/Jade-06A.blend)，使用 Blender 5.2.3 LTS 打开。高模通过 Git LFS 存放，完整文件为 389,803,873 字节。如果本地只有一个很小的文本指针，请在安装了 Git LFS 的仓库根目录执行以下命令。

```sh
git lfs pull --include="ArtSource/Jade/Review/Jade-06A.blend"
```

贴图已内嵌。默认相机为正面，按 F12 渲染。微笑已包含在基础形态中，两个放松嘴角的形态键默认值均为零。保留身体遮罩和训练服。离线打开 [Review/index.html](Review/index.html) 可以在实模与 A 图之间滑动比较。A 是基于上一版渲染生成的 AI 设计参考，部分正脸色彩采样用于三维皮肤材质。白模保留眉睫和灰度眼球以便观察视线。

## 造型审阅范围

静态高模，尚待用户视觉确认。侧面马尾拱顶比 A 略高，发梢向后收以避开训练服。原 LL01 运动控制和 Unity 工程保持不变。未做本版运行时 LOD、动态变形或设备验收。

- [网格与眼部检查](Review/checks.json) 含 224 个颈部配对点、眼睑与五个核心网格的静态检查。缝制门襟与上衣的接触面不计入检查。
- [耳根检查](Review/ear-check.json) 记录耳廓与头皮的贴合情况。[马尾检查](Review/tail-check.json) 只覆盖发圈与垂下的马尾，未覆盖全部发丝。
- [版本与来源清单](Review/sources.json) 记录贴图、模型、渲染和工作缓存来源。发布副本移除了本机路径，重新校验了 12 张内嵌贴图和 9 张渲染图的像素，并重开工程复核几何。
- 本目录保留 06A 制作和检查脚本及其依赖。单独打开高模无需脚本。要从前序版本重新生成，需要另备 Jade 05、原始扫描、Vitruvian 和本地制作缓存。为避免重新分发原始扫描，分支没有包含这些输入。

## 来源与修改

面部起伏取自 Digital Reality Lab 的 [HSRD-100 (2025)，HSR0028-Body-062](https://huggingface.co/datasets/digitalrealitylab/HSRD-100/tree/30afa4d7d40a2096bd9394c1d62a27002928a381/data/HSR0028/HSR0028-Body-062/scans)，按 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 署名。已重采样面部，重建颅顶、颈部与下颌，调整眼睑、微笑、肤色和 UV。肖像与商用许可需另行核对。

身体、耳部基础和 4K 身体纹理来自 Sean Buckley、Olaf Delgado-Friedrichs、Upliner 等贡献者的 [CharMorph Vitruvian](https://github.com/Upliner/CharMorph-Vitruvian/tree/c252d1fc7f00ba59d87b66b3d32fa3471fc6ee44)，采用 [CC0](https://creativecommons.org/publicdomain/zero/1.0/)。已调整比例、四肢、耳廓与颈部衔接。训练装、眼部细节、眉睫、梳发和马尾采用项目内制作的几何及材质。
