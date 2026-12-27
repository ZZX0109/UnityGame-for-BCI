# R6 数据登记

访问日 2026-12-27。只在 /workspace/cache 或指定仓库外目录保存原始数据。归档下载前大小和 SHA256 待核实，下载后见 manifest.json。仓库只提交代码、合成样例、配置、匿名统计和必要署名，不提交人体原始数据或原始试次。许可不推及其他资产。

* [UCI 481](https://archive.ics.uci.edu/dataset/481/emg+data+for+gestures) N. Krilova, I. Kastalskiy, V. Kazantsev, V.A. Makarov, S. Lobov (2018), EMG Data for Gestures, DOI 10.24432/C5ZP5C，CC BY 4.0。uci.zip 约 17 MB，两个采集轮，ms、8 路、标签 0–7。未给传感单位与既有硬件滤波，识别和回放用，不做临床解释。0 未标，7 非全员。
* [GRABMyo 1.0.2](https://physionet.org/content/grabmyo/1.0.2/) Jiang, Pradhan & He (2022) DOI 10.13026/dzhr-nj10，CC BY 4.0。原文 Pradhan, He & Jiang Sci Data 9,733 DOI 10.1038/s41597-022-01836-y，PhysioNet Pollard et al. DOI 10.1038/s44360-026-00096-z。计划 Session1/2 participant1 gesture16/17 trial1 .hea/.dat，10240×32，2048 Hz，约 2.6 MB，四列未用。仅比较跨日同人小样本。
* D3 仅引用本库 R5 固定回归统计，绝不当盲测。
* [CMU Graphics Lab Motion Capture Database](https://mocap.cs.cmu.edu/) NSF EIA-0196217。拟用 01/07 骨架与步行 .asf/.amc，轴顺序随文件，约数 MB，按官网 FAQ 复核后仅用于离线运动分析。
* [AndyData](https://zenodo.org/records/1472214) 待查文件、大小和许可，仅在允许时分析配对运动趋势。其余候选不默认导入，尤其不使用受限的 ARCTIC、PartNet-Mobility、ContactPose、公司数据或厂商模型。

A/manifest.json 保存 9 个实际文件的字节数与 SHA256。查阅 CC BY 4.0 署名和修改说明后运行 python -B Tools/R6/acquire.py --cc-by-4 ../cache。A 使用去直流窗口统计和标准化回归，未发布权重。PhysioNet 的实际目录为 participant 而非介绍中的 subject。按 MotionSequence.txt，16 握拳，17 静息。头文件映射 1–16、18–23、26–31，校验 16 位交织格式、首值与校验和。

E 检查 CMU 原站 FAQ 503/403 后，另查 fairmotion 存档仓库的示例清单、数据出处与许可。仅核实来源且使用许可允许的样本才作实测，不继承代码许可。候选 CMU 公开动捕的离线分析按计划中 E1 的官方声明，不再分发。

E1 只读 [fairmotion/tests/data](https://github.com/facebookresearch/fairmotion/tree/e400e564deac93bb74ffecd9c366d76b3406e217/tests/data) 下 01.asf、01_01.amc、11.asf、11_01.amc 作为匹配测试记录。BSD-3-Clause 针对 fairmotion 代码；不搬运代码或人体记录。文件头与实际比例另核。使用所给 CMU 非再分发分析授权说明。

E 实跑 fairmotion e400e564 的两对数据，SHA256、字节和样本量见 E/motion.json。头部标有 Copyright (c) Facebook, Inc. and its affiliates。仅作为 CMU 格式公开测试样本，不确认上游动作类型或商业再分发权。ASF 声明 0.45 文件单位/英寸，按 CMU 约定乘 0.0254/0.45 米。无标定的映射误差 NA，足接触为高度代理。可在缓存目录另建只读检出后 git show e400e564:tests/data/01.asf 等四项导出到外部缓存，运行 python -B Tools/R6/mocap.py ../cache ../motion.json。

F2 Maurice et al., AndyData-lab-onePersonWithExoskeleton，DOI 10.5281/zenodo.1472214。DataCite 元数据确认 CC BY 4.0、12 人、全身运动学/地面反力/肩背肌电/代谢心率等、有无 PAEXO 过头指向。Zenodo API 和记录页返回 403，未访问文件，大小校验 NA。后续 curl -fL https://zenodo.org/api/records/1472214 -o ../cache/andyinfo，确认 CSV/标准格式实际列、单位和动作事件，逐人匹配同次目标与方向再分析。F3 非 EEG 配对，本轮不取。
