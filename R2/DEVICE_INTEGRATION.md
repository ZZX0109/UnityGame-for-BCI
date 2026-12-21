# 设备边界与复测
PICO 使用 BareHandContactCheck.unity 和 BareHandFreedomLabBuilder.BuildTraining。包名 com.neuralife.barehandfreedomlab.training。头部稳定定位后，食指在上一项、重试、下一项或诊断处停留 0.8 秒。诊断显示左右道具编号、指对位和漂移毫米，切换时刷新日志缓冲。编辑器 F8 可切换。每次运行从 Application.persistentDataPath 取 contact-check-*.ndjson，到本地独立会话目录保存，避免上传个人轨迹。原始传感器相机帧号不可用。

不连接实体手套、灵巧手，不操作患者。仅在得到正式协议后接收只读设备测量。目标、命令、ACK、模拟反馈与实测必须分开保存。

## 当前对照包
- A · 9fe67e65 · TrainingA.apk · 1CD7F487A3E37703A96DF74813632D590D46AF085675B93046DF898B1CF59DB9
- B · 7ee8e9e8 · TrainingK.apk · BF5971C3DDEF23FC71E5A22D4502D8433F5C9210830195CA7C37CB3A276C1BF9

两者同包名，不可并排。均未安装。测试前保存独立的录像与日志。人工表使用副本，观察结果填通过、失败或不确定，两项异常填是、否或不确定。A 缺 attempt 时仅将人工核对后单独裁出的单试次日志标为 -1，不用于时延。python Tools/R2/matrix_check.py 矩阵副本 检查成对证据，仅统计人工填写的结论，不自动判读录像。

B 计时版 · 2a15b045 · TrainingMeter.apk · SHA256 253B285BB60EEED65B5BDA3F63070B763C6EC80A52EC79219054BDFD07A09EFC。ARM64 与 v2 签名已验证。与 A 同包名，尚未安装。对照实验的同一批次仅选一种 B，记录具体 SHA。基线不含新日志，使用独立录屏和单次剪出的旧会话，attempt 标 -1，不用于新字段延迟统计。
历史候选 B 为 d842c167，TrainingFinal.apk，SHA256 0BB0A1D1CECF7C00326900E49854ABA9C6B78E5FCBABFE6F78D711EFF3943DC2，ARM64 与 v2 签名通过。未安装。
## 仿真入口
r2/eeg-intent 的 R2/EEG.md 说明输入生成。NEURALIFE_R2_INPUTS 指向本机 EEG/R2Inputs，NEURALIFE_R2_REPLAY 仅在单独的灵巧手或手套编辑器进程中指定一份 CSV。裸手物理场景要移除此单文件变量。五任务以手动操作为基线，另有 SIM、FAULT、CUE 和 PRED。CUE 属于理想提示，PRED 是离线历史分类。四个入口共享同一 R2Replay.cs，时钟倒退或停更撤销请求，手动重开试次。RH5 13 个目标、模拟反馈与五个从动估计独立。手套模拟没有角度或气压实测。R2 只读手套接口复用 ReadOnlyGlove 队列和 SampleGate。CAN-FD 表长冲突，只有候选解析，没有控制硬件。

## 当前唯一推荐 B
本地 R2-evidence/TrainingReturn.apk，SHA256 84F1307892FB78F1ED83EC9BD62201BDDC218F0A62314D16FC7ECDE3E62320EF。包名同 A，arm64-v8a，v2 验签通过。前几版仅供对照。未安装到头显。测试前先备份现场记录，保持配对条件一致。

- 本轮流线和皮肤检查只在 WinEditor 合成腕指输入复测。PICO 候选未换包。RH5、手套和桌面 R2Replay 文件一致，来源仍是模拟或历史数据，未发设备命令。

## 18:35 本地候选
TrainingFlow.apk 构建和签名验证通过，com.neuralife.barehandfreedomlab.training 含手追踪权限、ARM64。未安装，未采集设备帧。桌面测时不能用于估计头显 FPS。RH5、ZRH300 沿用仿真和只读入口，未发送命令。

## 20:40 只读边界
TrainingClock.apk 源码 03f1394b，arm64-v8a，PICO 手追踪权限和 APK 签名验证通过。没有安装和硬件闭环。tracked-training/1 新增 dynamicAt、stale。dynamicAt 为 Unity 回调时间，缺失为 -1。手套夹具 3 帧排除 1 个 ACK，配对时间差 P95 为 56 ms，不能当作硬件延迟。

## 2026-12-18 22:39
TrainingSide.apk ARM64 签名验证通过，未安装。r2/rh5 的 Tools/R2/feedback.py 仅从文件读取，拒绝目标时间倒退、同刻冲突、故障 ACK 和混合手号。附件 3 帧 FIXTURE 的目标配对年龄 P95 56 ms，不能作为设备延迟。

## 2026-12-19 00:35
r2/rh5 b76d2176 的 feedback.py 可选 --end-rx 使用与 rx 相同的秒时钟。尾段 150 ms 通过，151 ms 拒绝。ACK 只能延长观察窗。未指定终点仅查到最后可见事件。R2Replay.cs 在四个工作树摘要一致。无总线访问，缺 RH5 授权和读回、手套厂家协议及 PICO 人工对照。

## 2026-12-19 02:44
RH5 206ca014 的只读审计拒绝没有手号的 RH5 MEASURED。手套 FIXTURE 三帧中各通道各一个变化样本，目标变化 MAE 为 0.3、0.4、0.4、0.4、0.4。指令、ACK 与独立测量继续分开处理。无设备控制、试戴或总线访问。PICO 静默由软件注入，仍用 TrainingSide.apk 等待实机对照。

## 2026-12-19 04:48
XR 使用物理消费样本的单调时钟，对各手独立判断间隔，复用 150 ms 有效期。该时钟不等于传感器采样时刻。RH5/手套文件审计新增反馈平台段，只限连续且完全配对的有效流，ACK 不延长区间，不据此断言实物故障。没有控制或连接任何实体设备。

## 2026-12-19 06:48
手套 FIXTURE 第一通道在示例峰峰区间 0.021 内持续 150 ms。原完全持平和断连判断保持独立。RH5 仍缺授权反馈，ZRH300 仍缺正式协议。未进行人工佩戴或实体控制测试。

## 2026-12-19 08:46
RH5 离线候选解析器排除明确标记的本地发送回显。手套与 RH5 的首次同向、反向、无合格基线、目标被替代和记录截止分开输出。两套记录均为 FIXTURE，未接总线或实体设备。

## 2026-12-21 09:12
RH5 与手套 FIXTURE 校验未连接真实设备。未部署新 PICO 应用，未采集或推送设备原始数据。
