# 设备边界与复测
PICO 使用 BareHandContactCheck.unity 和 BareHandFreedomLabBuilder.BuildTraining。包名 com.neuralife.barehandfreedomlab.training。头部稳定定位后，食指在上一项、重试、下一项或诊断处停留 0.8 秒。诊断显示左右道具编号、指对位和漂移毫米，切换时刷新日志缓冲。编辑器 F8 可切换。每次运行从 Application.persistentDataPath 取 contact-check-*.ndjson，到本地独立会话目录保存，避免上传个人轨迹。原始传感器相机帧号不可用。

不连接实体手套、灵巧手，不操作患者。仅在得到正式协议后接收只读设备测量。目标、命令、ACK、模拟反馈与实测必须分开保存。
