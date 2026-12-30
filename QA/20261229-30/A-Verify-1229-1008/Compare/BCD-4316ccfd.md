# B、C、D 新增差异复核

2026-12-29 10:42–10:45 本机时间，以 A 的 4316ccfdd6759cfe819a8559c37a62f29dd45daa 为固定比较点。只读检查源码、Git 历史及已有证据，未运行 Unity、未连接设备。以下结论对应当时快照，不代表后续 A 的实际接收结果。

| 模块及比较来源 | 发现 | 接入判断与最小复验 |
|---|---|---|
| B · Dual 的 790bd024 → 5ea0b30e | 仅三份 Unity 文件变化。BHandRig、BPractice、BPracticeTests 增加 EX02 配置编号、五输入分配假设、缺测和镜像。EX03 已有单轮标定与杯子配对。 | EX02 按需成组接入，不应直接说明已校准人体或已接设备。用 right-L-link-open-+0--0.04 对照模型净空，左侧样例 left-S-tendon-extend_Index--3-+0.04 复核食指。比对切侧、读回、重新标定与缺测暂停。 |
| B · 标定异常与按钮 | 现有 BPractice.Profile 和 Draw 在 GUILayout.BeginHorizontal 与 EndHorizontal 之间读文件、检查标定或开启仿真。空记录、未校准或文件非法时，异常会跳过 EndHorizontal。新配置载入也走同类路径。 | 优先将可能抛异常的回调移至布局结束后，或保证成对释放布局。首次无记录时点读回、重算，未标定时点开始，非法配置点载入。应留下明确拒绝提示，后续有效操作仍正常。 |
| B · 离线验证 | A 的 068a82a4 只接入 B 的 Unity 源。Tools/DualTrack 的 b_baseline、b_joint、common 增量与后续 b_fit、b_events 等工具仍留 B。 | 独立工具结果不算 A 的实测。若一起移植，需核对 Python 依赖、静态表编号和输入来源。 |
| C · CReview → E50 的 21314bbd | A 的 E50Series 已包括条件一致性与跳过无效邻点。WheelchairIndoor 还缺超距提示、E50 每轴超限时将输入判为无效、桌面 Atlas 视角近裁。E50Station 的 A 版特有 IStationStep。 | 保留 A 的每步失效优先和锁定流程。只补差异，复跑 E50InputModeTests、E50StationRoundTrip、越界轴和回中重授权。E50VenueTests 的场地样本可补充。 |
| C · 两种乘员 | 独立 C 的 SeatedAudit-C 草稿记录，中间 dce5e12e 将驾驶近裁统一改成 75 mm 后 Iris 衣物出现悬空弧带，原 114 项测试未捕获。21314bbd 只给桌面 E50 驾驶视角的 Atlas 用 75 mm，Iris 保留 35 mm。 | 保留最新体型处理和 E50BodyAuditTests。检查两体型握杆、驻车、H 切换、V 切回、桌面射线与画面下缘。Orbit、XR 及取物视角保持原状。7c639b0f 的着色器与 e50-v2.1 标记应成对接入。 |
| D · DReview → GooseD 未提交工作区 | 新 D 改用 Canvas 和鼠标 HUD，依赖 UnityEngine.UI。BreakfastTable.OpenStation 替代 A 的 BindStationPointer、StationPointer，并改在 Update 读鼠标。 | 不可直接替换。联动保留 A 的固定步读取、同一时刻失效先行以及重入清理。单独移植 HUD 需验证鼠标与联动互斥、暂停、重开、设置、换手和经典关。 |
| D · 按钮与外部清空 | 两版 OverHud 都漏掉第 5 关模拟驻车按钮，设计坐标 x 916–1176、y 294–341，现遮挡区域只到 y 282。新 D 的 AwaitingClear 要求外部抓握超时后再确认真正空手。 | 先防止独立练习按钮按下透传到桌面。外部事实接入需成对复核超时、旧释放、支持中张手、焦点丢失，不可借任务取消恢复驾驶。A 的鼠标联动不计真实手抓。 |

B 完整提交 5ea0b30eeb91ee2e75bfab95b38a9971987350fd。C 完整提交 21314bbd28c4260d0226e6d6cb030afbabf8754d，另有本地未提交的 SeatedAudit-C.md。D 的 71da17f29f2a0d90ef6614ad9d1637a9a5cf5ef6 不含独立早餐工作区改动。A 的原快照分别见 [C 来源](../CReview/sources.csv) 和 [D 来源](../DReview/manifest.csv)。

D 的 5 份更新运行时文件在 10:44:52 的本地 SHA-256 摘要如下。

| 文件 | 摘要 |
|---|---|
| BreakfastHud.cs | 57763766f31fd58cb523a7b884ef7a289aaa144d3d44b507a91fd72774a934cb |
| BreakfastOrder.cs | 0df60bfac458de5c3dd28e32d65d8037cf0d3b48858386d1aa876934bc8b42ab |
| BreakfastTable.cs | 0a0c7158d54942d684bc82135c1f35ed6102b53fd42fbaa1bc161d6437813a1f |
| BreakfastView.cs | baa2c8acfccc6cac50ba60cb58f84a45ac81a1a6281268282b8a87cf0aac4ce8 |
| Neuralife.GooseCove.Breakfast.asmdef | e5fe505b0795f661ecd13067f90d473e8c5e706f97c9371ad044579092648bea |
