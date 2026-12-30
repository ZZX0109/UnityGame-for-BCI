# C · E50 V2.1 停车与取物交接

2026-12-29　仅桌面软件仿真 · 未标定 · 保留本地独立分支

**启动**　双击 [Release/Start-E50.cmd](../Release/Start-E50.cmd)，确认右上角 E50 预览 · 未标定，驾驶视角按 F7，入桌前 F8 切换单杯与三杯。停稳后 C 进桌，N 开三杯。[操作卡](../Release/Parking-Practice.md)　[同机位对照](../Release/Review.html)　[试次报告](../Release/Evidence/Reach/index.html)

**回退**　只需关闭提示时再按 F7。若要运行完整上版，先退出当前程序，再双击 [旧版启动脚本](../../E50-C-1229/Release/Start-E50.cmd)。旧包 [21314bbd](../../E50-C-1229/Neuralife-E50-21314bbd.zip) 与 [本轮包 6166d50b](../Neuralife-E50-Parking-6166d50b.zip) 分开存放，均已核对 SHA256。旧源码分界为 317aa999，程序 21314bbd。无需切换或重置任何工作树。

## 供 A 选择的本机补丁

参考目标 `optimization/hands-unified-1228` 的 `5e68521ac3fb7b958b3538f706191bc7d68f5cdf`。C 候选为 `feature/e50-sim-20261228` 的 `6166d50b17b4c3b373ecde60b0bd74d7aa838be8`，本地头 `8a383f2d` 只增加报告工具和说明。未推送、未合并，也未向其他人发送文件。补丁按 A 的现有代码生成，不能直接用于不同版本而不检查差异。

|选项|取用范围与依赖|对应测试|
|---|---|---|
|[01 车旁许可](01-station.patch) · 3 文件|对应 C 的 e576c162，按 A 现有 IStationStep 生成增量。只改 E50Station，带 E50PermitTests 和 meta。保留一次固定步通知，核对回调前后的任务实例、epoch、输入、锁车、根节点与超时。可单独评估。|E50StationPermitPerFixedStep 6 项与 E50StationRoundTrip 5 项，见 [许可约定](../Release/Station-Parking.md)|
|[02 桌面练习](02-practice.patch) · 9 文件|对应 5abcc645。E50Workspace、E50ReachPractice、E50ReachOverlay 及其 meta，连同 DockingTask、TableCup、WheelchairIndoor 一起取用。依赖原 E50Station 的 Fresh 和 External、既有车辆与室内桌面。|配合 03 复核启停、遮挡、无解、锁车、轨迹和安全候选|
|[03 C 专项测试](03-tests.patch) · 8 文件|对应 6166d50b。依赖 02。含 E50ApproachTests、IndoorTests 改动及 E50PracticeTests、E50ReachTrace、E50RetryTests 和 meta。|E50Practice、E50CenterProbe、E50SingleCupFromApproach、E50RetryAfterReachFailure、E50ObliqueSingleCup、E50SeatAndTableReach，以及 Wheelchair 全套|

Unity 2022.3.62f3c1，Win64。沿用 Wheelchair.asmdef 引用 Unity.InputSystem、Neuralife.PicoXR、Neuralife.GazeInput、Neuralife.VirtualHand.Runtime、UnityEngine.UI、Neuralife.Mobility。PlayMode 依赖 Unity.InputSystem.TestFramework 和测试程序集。保留 A 的 ChairCollisionGuard、DifferentialDrive、E50Selection、早餐适配器、测试与程序集配置，补丁不修改场景。D 的正式车旁许可仍从 IStationReader.Current 读取，IE50ReachReader 只提供练习快照，外部任务不输出行驶建议。

[补丁核验记录](PatchCheck.json) 列出全部路径、提交、SHA256 与新增资源标识。在临时副本按 01 → 02 → 03 检查并应用，再按 03 → 02 → 01 反向验证。以 Git 库内 LF 字节为准，20 个受影响文件应用后与 C 相同，撤销后与 A 原始内容相同。7 个新增 meta 标识在参考目标 Assets 中未发现重复。A 的真实工作树没有应用这些补丁。未执行 A 整合编译、早餐联调或统一验收，后继版本仍须按实际差异和 A 的许可测试复核。

## 本轮 C 完成检查

|核对项|结果与证据|
|---|---|
|原位与首个超距|关闭提示后四起点单杯 4/4、三杯 2/4。385 放低 −2.3943 mm，388 搬运 −0.0899 mm。[逐段余量](../Release/Evidence/Reach/phases.csv) · [旧版帧表对照](../Release/Trajectory-check.csv)|
|练习提示与候选|0.70 m 不变。四组静止各 100 步、10 次重算、状态零变化。[视线](../Release/Evidence/Reach/Views/occluded.png) · [取放遮挡](../Release/Evidence/Reach/Views/blocked.png) · [无解](../Release/Evidence/Reach/Views/no-solution.png) · [锁车](../Release/Evidence/Reach/Views/locked-388.png)|
|静态姿态|[125 点热图](../Release/Evidence/Reach/workspace.html) 中 65 点符合停车几何，42 点满足原 B 条件，26 点通过三条参考路径。余下 39 个合格停车点中 16 个有建议。网格没有逐点执行三杯。|
|重新停车与变体|两条失败路线原地左转 1.75° 后均三杯完成并倒车。两种斜入均完成，六种座高与桌高组合有五种完成，53 cm 配 72 cm 抓取超距 6.897 mm。[重试表](../Release/Evidence/Reach/paired.csv) · [19 个试次](../Release/Evidence/Reach/summary.csv)|
|专项与回放|[EditMode](../Release/EditFull.xml) 29/29、[PlayMode](../Release/PlayFull.xml) 136/136，均 0 失败、0 跳过、0 不确定。[Windows 回放](../Release/Verification.json) 6/6，共 13,936 步。超距拒绝属于预期回归用例。|

本次复核使用原 C 构建及其合成试次、日志和逐步截图。未重新构建，未录制新的连续视频。人工驾驶与取物体验留给用户。头显双眼近裁、驾驶视角、手柄和帧时间待测。未连接实车，尚未进行个体或实车标定。
