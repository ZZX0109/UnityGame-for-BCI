# 外部设计参考

2026-12-28 阅读项目说明，版本为当次独立查询的远端 HEAD。网页与该 SHA 未逐字比对。仅借鉴设计，自行实现，无上游改动或代码、权重、CAD、模型、样例和数据再分发。表中许可仅指页面列示的软件许可，不得将其扩大到硬件和数据。下方另列本机数据复算的独立许可。

|编号|说明文件与版本|软件许可线索|借鉴与本地替代|
|---|---|---|---|
|O01|[strictdoc-project/strictdoc/README.md](https://github.com/strictdoc-project/strictdoc/blob/cf77ba8a3276e5622023b6c6829e088bdebf6258/README.md) cf77ba8a3276e5622023b6c6829e088bdebf6258|Apache-2.0|需求到验证双向索引 · S01、L5|
|O02|[nunit/nunit/README.md](https://github.com/nunit/nunit/blob/f50d4ab28ec4236e0891815af27178e8f305fb53/README.md) f50d4ab28ec4236e0891815af27178e8f305fb53|MIT|参数测试和回归 · S01、S08、P03 与原生逻辑的参数化测试、故障与回归。保留项目已有 Unity Test Framework 版本|
|O03|[Unity-Technologies/XR-Interaction-Toolkit-Examples/README.md](https://github.com/Unity-Technologies/XR-Interaction-Toolkit-Examples/blob/881f7e197c7b0958621ebd1a05f249bbe254d36f/README.md) 881f7e197c7b0958621ebd1a05f249bbe254d36f|待逐文件核实|选择权切换 · S02、S06|
|O04|[dexsuite/dex-retargeting/README.md](https://github.com/dexsuite/dex-retargeting/blob/3f56141bc8bd2760d5e452e382937269554ebb21/README.md) 3f56141bc8bd2760d5e452e382937269554ebb21|MIT|指尖相对向量 · S02、R03、T02、T03|
|O05|[CadQuery/cadquery/README.md](https://github.com/CadQuery/cadquery/blob/5d71e5f8fefd399a12443bba4a87f6506992d7a0/README.md) 5d71e5f8fefd399a12443bba4a87f6506992d7a0|待核实|可编辑尺寸驱动几何 · S03、R02|
|O06|[opensim-org/opensim-core/README.md](https://github.com/opensim-org/opensim-core/blob/7e60ab548bd77562a78d1fdac1447a7bec64c17f/README.md) 7e60ab548bd77562a78d1fdac1447a7bec64c17f|Apache-2.0|肢段与关节轴 · S03、R01、R06|
|O07|[HCI-Lab-Saarland/ExoKit/README.md](https://github.com/HCI-Lab-Saarland/ExoKit/blob/adcad9f8870bc1cef6bd720ac43b27cf97a526ad/README.md) adcad9f8870bc1cef6bd720ac43b27cf97a526ad|待核实|可调腕托与上肢安装 · S03、R01|
|O08|[sccn/liblsl/README.md](https://github.com/sccn/liblsl/blob/2ed2d73016f2c7402881b99b98c6b3c7697cb44d/README.md) 2ed2d73016f2c7402881b99b98c6b3c7697cb44d|MIT|来源时钟与延迟窗口 · S04、S07、R07、T06、T07|
|O09|[LibEMG/libemg/README.md](https://github.com/LibEMG/libemg/blob/c9b0bdc5ceadb2b36bcb2f006877e5ba1b4b974b/README.md) c9b0bdc5ceadb2b36bcb2f006877e5ba1b4b974b|MIT|肌电会话先于分窗 · S04、R06、R07|
|O10|[mne-tools/mne-python/README.rst](https://github.com/mne-tools/mne-python/blob/ed8dd59d337f3cfe2dfe6d5599ff19e4a7ea57ed/README.rst) ed8dd59d337f3cfe2dfe6d5599ff19e4a7ea57ed|BSD-3-Clause|离线事件与时序 · S04、R07、T06|
|O11|[ros-controls/ros2_control/README.md](https://github.com/ros-controls/ros2_control/blob/9af02698ea68613fd29a59211c012bd82e1a9f23/README.md) 9af02698ea68613fd29a59211c012bd82e1a9f23|Apache-2.0|状态命令分离 · S05、R05、T03、T07|
|O12|[naubiomech/OpenExo/README.md](https://github.com/naubiomech/OpenExo/blob/523852aaa184e9b3cf6b67ffcb4316a07c09ba0a/README.md) 523852aaa184e9b3cf6b67ffcb4316a07c09ba0a|待核实|传感与执行分层 · S05、R01、R04、R05|
|O13|[google-deepmind/mujoco/README.md](https://github.com/google-deepmind/mujoco/blob/f282b94579a3818c7aa13b42f30fad1e9f0b97ef/README.md) f282b94579a3818c7aa13b42f30fad1e9f0b97ef|Apache-2.0|关节接触和传动 · S06、S08、R04、R05、T02、T04、T05|
|O14|[ros2/rosbag2/README.md](https://github.com/ros2/rosbag2/blob/1d1748f611d343f419116022a7806620f96398f6/README.md) 1d1748f611d343f419116022a7806620f96398f6|Apache-2.0|消息时序与重算 · S07、T07|
|O15|[TangRobot/MFE/README.md](https://github.com/TangRobot/MFE/blob/19c6b9b6302746ee0fe1695218f3c48d06ec6fc7/README.md) 19c6b9b6302746ee0fe1695218f3c48d06ec6fc7|MIT|逐指映射结构 · R02、R03、T01、T02、T05|
|O16|[MengyangGao/hand_exoskeleton/README.md](https://github.com/MengyangGao/hand_exoskeleton/blob/a5d6a1de1cad0b27d47d62ecb8d4f4c7c4600ad7/README.md) a5d6a1de1cad0b27d47d62ecb8d4f4c7c4600ad7|MIT|刚性四指和腱索拇指 · R02、R03、T01|
|O17|[molanocortes/takto-one/README.md](https://github.com/molanocortes/takto-one/blob/39d178c45ff73601c3f249f42838e4a784db4b77/README.md) 39d178c45ff73601c3f249f42838e4a784db4b77|分项待核|多编码器可观测性 · R03、T01|
|O18|[MyoHub/myosuite/README.md](https://github.com/MyoHub/myosuite/blob/16bee1a93a33f373337ac42a144f9ec944d9c4cc/README.md) 16bee1a93a33f373337ac42a144f9ec944d9c4cc|Apache-2.0|能力扰动敏感性 · R04、R06|
|O19|[moveit/moveit2/README.md](https://github.com/moveit/moveit2/blob/93e077cff05639ada919116809d93aaf7d2e6e5d/README.md) 93e077cff05639ada919116809d93aaf7d2e6e5d|BSD-3-Clause|逆解连续与避障 · T03、T04、T06|
|O20|[microsoft/playwright/README.md](https://github.com/microsoft/playwright/blob/854ed017757ddb4c8f064fbc8360e1f6e2c8921e/README.md) 854ed017757ddb4c8f064fbc8360e1f6e2c8921e|Apache-2.0|页面验收和导出 · P01、P02、P04|

## 补充数据来源与处理

以下只登记出处和派生指标，原始数据、逐人报告、第三方程序均不进入 Git。旧版 R6 的历史访问状态按原文保留。

- R06 使用 Pauline Maurice 等的 [AndyData 实验记录](https://doi.org/10.5281/zenodo.1472214)，[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。依照原说明表 1 和 CSV 单位行，从第一块状态事件截取 60 Hz 映射后的右肩三个坐标，弧度换算为度。按起点、大小和顺序分组。没有将过头指向记为抬臂、康复或真实电机响应。说明文件和所选分段均取自同一版本。派生处理见 Tools/DualTrack/andy.py。
- S04、T06 使用 Bianca Lento 等的 [3D-ARM-Gaze v1.0.0](https://doi.org/10.5281/zenodo.10567366)，记录页元数据为 [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0)。按 MainDataExplained、SummaryOfFiles 及排除表过滤，在各自 Unity 世界系内对比虚拟臂和显示臂，另算双眼视线偏差。只提取 s1、s2 同一阶段。读取器见 Tools/DualTrack/gaze.py。
- R07、S04 复用 [UCI EMG Data for Gestures](https://archive.ics.uci.edu/dataset/481/emg+data+for+gestures)、[GRABMyo 1.0.2](https://physionet.org/content/grabmyo/1.0.2/) 和原 R6 [来源及范围表](../../R6/DATASETS.md)。按原清单核对压缩包与记录，保留原被试和会话划分。E13、E16 按 [R6.1 记录](../../R6/R61/DATASETS.md) 和工具内指纹复核 CMU 动作数据。仅报告复算汇总。不可将可访问的回放推定为许可采集新的用户信号。

## B 专项参考 · 2026-12-29

|应用|开源设计或文献|本次选择与边界|
|---|---|---|
|B1、B2 手骨、机构和校准|O04–07、O15–17，另核对 [OpenSim Core](https://github.com/opensim-org/opensim-core)|人体与机构各自正解、分离安装扰动。未引入人体参数或运行 OpenSim|
|B3、B4 主动进展与退让|O08、O11、O12、O14，[机器人训练控制策略综述](https://pmc.ncbi.nlm.nih.gov/articles/PMC2710333/)|固定辅助、按需辅助、示教分组。门槛和噪声为项目合成设置|
|B5 信号窗口|O08–10、O14、上表 GRABMyo|原会话核对、保留静息和拒绝，不复刻缺口|
|B6 右手和七轴|O04、O11、O13、O15，[dex-retargeting](https://github.com/dexsuite/dex-retargeting)|比较位置与向量损失。保持原关节约束、惯例和从动关系，不导入外部手模|
|B7 动力学与联动|O01、O02、O08、O11、O13、O20，[MuJoCo 建模文档](https://mujoco.readthedocs.io/en/stable/modeling.html)|按本项目方程构造独立 MJCF。外部输入经无通信能力的索引验证。使用本机已有求解器|

未复制外部模型、厂商网格或文章内容。依赖软件、源码、数据和设备材料分别核对权限。
