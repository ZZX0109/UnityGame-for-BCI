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

## 第三次续作 CMU BVH 试读 · 2026-12-27 23:27 +08

负责人 Codex。CMU 官网 FAQ 两次均 503。核对 [Bruce Hahne 2010 转换说明 USAGE RIGHTS](https://github.com/una-dinosauria/cmu-mocap/blob/09a07f54f3bbb58797325f009282d0b2048a2871/READMEFIRST.txt) 及同版本 cmu-mocap-index-text.txt。原作者允许研究和商业使用，转换者未加限制。仅本地离线评价和训练，禁止上传原始动作或权重。The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217. 使用该存档的 09a07f54 版本，先读 11_01 与 01_01 检查骨架、单位、时间和动作数据。校验后预计最多 22 份约 33 MB。旧记录不作为训练，新记录按 CMU 编号和完整片段划分，编号不等于独立身份认证。去除转换者附加的第一帧 T 姿势。验证不采用逐帧对齐，模型不得以隐藏点标定或选参。

23:29 +08。试读 01_01、11_01 的 BVH 后发现转换删除了非零胸段、腕部骨长，不能按原 20 点直接等价评价，停用该转换。改用 [CMU 的 ASF/AMC 公开镜像](https://github.com/sxaxmz/CMU-Dataset-Partially-Labelled/tree/f138249d5133b2eecf55e6602b83a0c35a891ee9/Rotations)，只取原始格式，不取第三方标签、程序或分析结果。沿用 CMU 原始数据许可及致谢，负责人 Codex。计划先验一对，再取总计 44 个文件约 29.2 MB 于外部专用目录做时序训练与跨人验证。按完整主体重新划分，不混用镜像的按动作训练测试目录。训练仅 02、05、06、09、13、16、49、55，旧 01、11 只做回归。10_04、14_20、15_01、17_02、93_06 是五个新留出编号。通过字节与 Git 对象校验后只在冻结后评分，不据其结果再选模型。

## 同一主体的新片段 · 2026-12-27 23:54 +08

负责人 Codex。继续使用上列 CMU ASF/AMC 镜像同一固定提交及许可。在原 8 个训练编号内划出 06、09、49 做开发，测试片段不用于选参。增加 10_05、14_06、15_09、17_01 的原始 AMC，共约 15 MB，和编号匹配的既有 ASF 配套。用途为冻结后跨片段压力测试，属于原五个留出编号中的四个，不能计成四位新主体。仅保留路径和 SHA256，原始动作与模型不随仓库发放。35 号只有动作缺配套骨架，不配用他人骨架。下载失败或独立正向运动学不一致则明确记录，不替换动作。

## 第四次续作 · 2026-12-28 01:51 +08

Codex 仅对前述 CMU ASF/AMC 镜像 f138249d5133b2eecf55e6602b83a0c35a891ee9 继续执行离线训练与验证。沿用同一 CMU 许可范围，The data used in this project was obtained from mocap.cs.cmu.edu. 先重跑 48 文件旧清单。预登记另取原 8 个训练编号中 Rotations/Training 未用的 60 个 AMC，按镜像树约 26.80 MB。用原骨架，逐文件核对 Git 对象、大小、SHA-256 和重复项。绝不引入新验证主体到训练组。追加数据只在外部缓存，仓库只留清单和汇总，不分发原始记录或模型。

上述 60 份训练文件总计 26,803,610 字节，四份首次 HTTP 503，二次重试成功。全部核对 Git blob 与本地 SHA-256，并与原 48 份清单比对去重。见 [追加训练清单](cmu-extended.json)。原始文件和新训练模型均未纳入仓库。
