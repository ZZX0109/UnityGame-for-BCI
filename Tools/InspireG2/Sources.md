# 来源与复核边界 · 2026-12-15

## 机械模型

- [天工 Dex 独立右手包](https://github.com/luckylhf/Tienkung_Dex_Model_All/tree/01adf773a116709357e265b987664b4a0349bedd/Inspire_RH5DG2/RH5DG2_R) 由 luckylhf/Tienkung_Dex_Model_All 收录，RH5DG2_R 1.0.0。项目 README 和 package.xml 将此子包标为 BSD，包声明作者为 none，未给出具体 BSD 版本。仓库根许可为 OpenAtom Open Hardware License 1.0。保留两份声明。网格仅用于本机原型，不进入 Git 补丁。公开再分发前应确认具体署名、条款和原厂权利。
- G2Sources.json 保存每个文件的 SHA-256。检查 STL 二进制长度为 84 + 50 × 三角面数。32 个不同路径均为网格。视觉原点和旋转全零。SI 单位，URDF 正向运动学按父变换、平移、Rz Ry Rx、关节轴转动依次组合。Unity 使用 (y,z,−x) 和反向三角形绕序，掌面法向近似指向模型 +X。食中指 yaw 正角使指腹向模型 −Y。指腹代理中心为 force_sensor 局部 (0,1,−5) mm，半径 6 mm，局部 +Z 作外法线。此几何取自传感器网格包围范围的近似，未通过实物标定。掌部三区在根坐标中另设显示锚点。
- [E4R-T1 页面](https://en.inspire-robots.com/product/rh5dg2/) 和 [下载页](https://en.inspire-robots.com/download/) 用于核对型号。产品页标示 EtherCAT 与 CAN FD。按 [手册 V1.4](https://en.inspire-robots.com/wp-content/uploads/2026/09/RH5DG2-User-Manual-V1.4.pdf) 图 5、表 35/40 及 49 核对自由度、角序和触觉字段。2.4 节与 2.6 节为不同接口。2.6 节概述提及分布式时钟，后文又称当前不支持 DC，保留待厂商核对。表内分辨率不可推为测量精度。设备字段的 0.1 度编码不确定机械零位。配置 zero、sign 是软件关节坐标的恒等约定，不用于设备转换。
- [MFIWO 配置和源码](https://github.com/MFIWO/xr_tele/tree/2d8c6420b8520728c27dd75d5bc9f4ba913ab9ae) 用于核对右手名称、DexPilot 指腹目标、返回重排和触觉分区。只读，不执行设备示例。配置第 1 项对应设备 11，第 12 项对应设备 1。PIP 允许上界由 min(1.4835299,1.568/1.1232) 决定。URDF 的拇指跟随为 1.0853。没有使用第二个 mimic 求解器。
- [Unity URDF Importer](https://github.com/Unity-Technologies/URDF-Importer) 和 [dex-retargeting](https://github.com/dexsuite/dex-retargeting) 仅作方案参考，运行时采用自有导入器和有界坐标搜索。无外部优化服务。10 轮逐维比较，惩罚开度偏差、穿透、偏离初值、指腹方向和相邻帧变化。B 只在捏合条件下启用。非有限或越限拒绝，超出捏合域保留 A。

## 输入与触觉

- [XR Hands 1.4](https://docs.unity3d.com/Packages/com.unity.xr.hands@1.4/api/UnityEngine.XR.Hands.XRHandJointID.html) 取右手 Dynamic 原始点。原程序集只有新增复制出口。缺腕、关键点不全、退化、时间差超过 150 ms、错侧或乱序均无新目标。跟踪时刻取应用接收时间，不是相机曝光。
- [Ninapro DB8](https://ninapro.hevs.ch/instructions/DB8.html) 使用已有 S1、E1 六段变换后数据。仓内 provenance 声明 CC-BY-SA 4.0。左手轨迹只作显式镜像和稳定性回归。共有 1,750 帧，40 Hz。DIP 与 PIP 同值且侧摆共用估计，类别不参与映射。
- [触觉监视与离线异常参考](https://github.com/jarhray/ws_rh5dg2/tree/be5ef0f2f3bd227f882e13566cb42b9cc2d5530c) 仅参考分区、掉线、归零和缺测处理。[Bench2Dex](https://bench2dex.github.io/) 及[触觉映射资产清单](https://huggingface.co/datasets/Bench2Dex/Assets/tree/cd1cea32a5e0deebf731417109801c0c290743b0/Robots_p/ur5%2BRH5DG2/tactile_sensor) 用来区分图像触觉与八区代理。未导入第三方算法或权重。LSL4Unity 和眼动模块未链接。
- [水果轨迹](https://huggingface.co/datasets/HyeonseokE/b2d-06_fruit_bowl_loading-rh5dg2-retargeting/tree/f2b229573391606e87eb24847fe62cc8cb97a8eb) 只下载 episode_000000.hdf5，许可标为 other。562×48，20 Hz，时间戳递增。见 fruit.json。qpos 未声明单位。[配套复合 URDF](https://huggingface.co/datasets/Bench2Dex/Assets/blob/cd1cea32a5e0deebf731417109801c0c290743b0/Robots_p/ur5%2BRH5DG2/urdf/Multi_UR5_RH5DG2_with_flange.urdf) 的食中指 pitch 范围 0–1.45735，而 mcp 为 ±0.26118，轴和层级与本台架不同。未经逐链坐标补偿及源单位确认不能把 pitch 改名为 yaw。保留检查，不向运行时输入。

## 记录契约

每行 v1 独立保存输入、标定、目标、反馈和参数。外部历史导入必须采用同一契约，feedback.source 另设历史来源标识，stamp 与 input.time 使用同一秒时基，q 为本文 13 路运动学弧度。每区 valid 区别缺失和零值，hasNormal、hasShear、hasDirection、hasProximity 单独标志可选字段。原样回放不重算设备记录，重新计算始终产生模拟反馈。无真实协议到弧度标定时请勿套用协议值。模拟压力为指腹代理与夹具间的穿入趋势减去基线并限幅，曲线值无量纲。双侧成立只表示两指在支撑物两侧接触，未验证载荷、抗滑、提起或完整网格间的碰撞。
