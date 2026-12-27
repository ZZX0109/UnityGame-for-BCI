# 数据使用登记

本轮执行人 Codex。沿用 [R6 输入清单](../DATASETS.md) 和 A/manifest.json、E/motion.json。仅本地算法回归与派生汇总，原始人体数据不推送。UCI、GRABMyo 作者及 CC BY 4.0 署名见原清单。新增 GRABMyo 1.0.2 参与者 2–6 的第一、二日 16/17 各一次，预计约 13 MB。下载前核对物理通道，校验文件大小、头部、首值、校验和。按完整会话划分，不作为握力。仅用许可允许的数据。

CMU 源骨架和动作配对只作公开样例分析。2026-12-27 请求 Zenodo 官方 API 的 1472214、10567366、13823986，均为 HTTP 403。未取得 AndyData、3D-ARM-Gaze、实物布料。未取得 ARCTIC 与 ContactPose 项目授权。不以公开代码许可替代人体记录许可。

## 完成情况

- [PhysioNet GRABMyo 1.0.2](https://physionet.org/content/grabmyo/1.0.2/) 已校验 24 对 WFDB，含原 1 号和新增 2–6 号，session 1/2，gesture 16/17，trial 1。新增 40 个文件。见 [文件名、大小与 SHA256](evidence/wfdb.csv) 和 [按人、会话及电极信号统计](day.json)。每个测试人每类仅一次，不能当成临床证据。原始文件、C# 回放输入、派生权重均留在仓库外。第 2 日不参与校准。
- [UCI 481](https://archive.ics.uci.edu/dataset/481/emg%2Bdata%2Bfor%2Bgestures) 的 72 条不改分割，参照 ../A/manifest.json。31 号第 1 段用于 C# 本地文件读取校验。13 个基线文件的哈希和 A/E 指标在 e822a7d 再验通过。
- [fairmotion 测试数据](https://github.com/facebookresearch/fairmotion/tree/e400e564deac93bb74ffecd9c366d76b3406e217/tests/data) 的 01、11 仅用于已取得样例的姿态回归。CMU 原站与 FAQ 复查受 403/503 限制，未取得五个新主体。网格缩放与失追均为额外注入。旧 HOI、交接按仓库记录只读汇总。
- [AndyData](https://zenodo.org/records/1472214)、[坐姿伸手](https://zenodo.org/records/10567366)、[布料实测](https://zenodo.org/records/13823986) 均缺可访问的原始文件、对应使用许可与字段说明。另需带尺度和骨骼映射的同一腕部网格及设备帧，才能做同姿态外部复核。ARCTIC、ContactPose 需先核准企业使用范围。没有将任何自建样例标为外部验证。

## 续作复查

2026-12-27 19:07 +08 再查 https://zenodo.org/api/records/ 下的 1472214、10567366 和 13823986，沙箱内与独立复查均返回 403。未取得文件或新许可。已有的 UCI、GRABMyo、CMU 仍沿用原始记录，衍生汇总按人或完整记录报告。未新增参与者，不将相同实录换一个脚本算作新数据。GRABMyo 只在本地授权缓存里重算。交付只包括合成试次和统计，没有原始人体信号、模型权重或视频。

## 第二次续作的使用范围

复用原 UCI 72 个记录文件、CMU 01/11 和原校验缓存，人员及时间分段未移动。未增加人体数据源。开发者已见两组结果，全部标为旧数据回归。deep/ 仅发布统计、诊断和合成实验摘要。新 PyBullet 夹具、探针、布料和锁芯输入均为程序生成，种子、工况、版本见 [协议](PROTOCOL.md) 和 [实测](DEEP.md)。授权限制与真实设备、模型、实物材料曲线、腕部参考及连续任务记录的缺口沿用上表，不上传受限原始片段或模型权重。
