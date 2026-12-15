# RH5DG2 右手实验台 · 第二轮离线验收

2026-12-15 · Unity 2022.3.62f3c1 · `codex/rh5dg2-second-pass`
基线 `df4c7c61798b7638a19c252b5f27d354a1520f49`
程序代码 `4154753f76e9d01646dca67218715fe818875e9f`。场景版本戳指向该程序提交。交接提交额外包含版本戳、说明与测试证据。桌面交付目录的 Sources/commits.txt 列出完整历史。

## 在 Windows 上复验

保留整个 Windows 目录，启动 InspireG2Lab.exe。选顶部「手动」，左侧「接触几何」。右拖旋转、滚轮缩放。「指尖近景」适合观察泡棉，「复位」适合看圆柱。每个动作前先切到指定起点，等右边显示已到目标。默认 40 Hz、4 rad/s、模拟延迟 60 ms。若暂停，下一帧才应用修改。

| 试验 | 操作 | 应见到的反馈 |
|---|---|---|
| 擦边 | 预备 → 擦边 | 26 mm 泡棉，食指最终间隙 1.60 mm，触觉为零 |
| 两指 | 捏合起点 → 两指 | 拇食两侧接触，中指仍有距离。下方连续滑块保留旧姿态控制 |
| 三指 | 捏合起点 → 三指 | 拇食中同时接触。偏心改到 30 mm，重设起点并再试，观察中指未触及的距离 |
| 包覆 | 张手起点 → 直径 30、38 或 46 → 偏心 0 → 圆柱包覆 | 100 mm 长横置圆柱。拇指中节参与，拇指指腹仍悬空。再试偏心 8 mm，观察包覆条件失效 |
| 释放 | 每组结束点释放 | 手指回中立，固定夹具仍在。包覆试验的掌面可保持相切 |
| 信号自检 | 单区自检 → 右侧点选区域 → 几何探头 | 单区只激励一个通道。几何探头可能同时覆盖两指。两者都不计为对夹 |

指示环表示球投影，白点为最近点，箭头表示夹具外法向。候选间隙来自本次受限前的运动步，最终间隙由反馈关节重算。压入趋势取候选负间隙的绝对值，模拟压强再按 3 mm 归一化并扣基线。相切可以没有压力。姿势、接触、支持、物体运动分别判断。当前场景为固定夹具，不能据此判定抓起、持稳或滑移。空间度量是离散球代理，未取得真实力或网格接触真值。

## 问题与回归

先只向首轮代码加入反例，在 Unity 取得 beforeEdit.xml 和 beforePlay.xml。报告提到的 RH5DG2_AuditCases.py 未随本地附件找到。[重建脚本](audit_cases.py) 以报告输入和锁定的 URDF 复算，不能证明和原脚本逐行一致。详见 [严格验收](StrictReview.md) 和 [抓握复核](GraspReview.md)。

| 检查 | 首轮或中间失败 | 当前实测 |
|---|---|---|
| 边角距离 | 食指 q[9] = 0.77 rad，旧间隙 −0.6143 mm | +1.603 mm。盒棱、顶点、圆柱端缘采用欧氏有符号距离，分段扫掠并二分限制 |
| 深屈曲 | MCP 91° 时 PIP 约 −60° | MCP 88–92° 往返和旋转侧摆下保持 +60°。夹角由实际三维指节计算，掌横轴只选方向 |
| 重复标定 | 同帧复用使预期开度从 63.397 mm 归零 | 单帧拒绝，旧值保留。五个稳定窗独立检验来源、帧序、角度波动和端点跨度 |
| 延迟指令 | 151 / 300 ms 后执行旧命令，偏移 0.20 rad | 两组为 0。149 / 150 ms 连续流仍可执行原队列，显式失效四组均清空旧驱动 |
| 头显台架 | 基座偏移误差 0.676831 m | 夹具中心 (0.036, 0.002, 0.550) m。父级旋转、非均匀缩放与子级局部坐标通过 |
| 暂停与缺测 | 改设置污染历史，失效帧可携带触区 | 冻结输入与配置，回放不写入手动设置。两端均拒绝 9 个矛盾样本 |
| 事件 | 重算及 CSV 导出遗漏 | 7 帧 91 通道行，5 个事件按 ID、顺序、时钟、来源、时间和试次往返。仅记录，不执行 |
| 释放路径 | 本轮首次场景串测在擦边回程碰到棱，见 R2play.xml | 改为回全零，保留扫掠碰撞。4 种按钮路径均断开手指接触并真正到位 |

## 结果与限制

- Unity EditMode 51 项通过，1 项未给采集文件而跳过。另用独立合成文件运行该回放测试 1/1 通过。PlayMode 4/4 通过。DB8 六段 1,750 帧在回归范围内。只执行灵巧手及原裸手相关程序集。
- [26 组接触结果](EvidenceR2/grasp_matrix.csv) 包含两起点、新旧两指、三指、短圆柱和侧壁约束包覆。新两指居中 2/2，三指居中和 +8 mm 共 4/4，+30 mm 为 0/2。包覆居中 6/6，+8 mm 为 0/6，拇指中节在侧壁，指腹尚差 21.39–24.80 mm。偏心失败样本用于检查误判，未声称算法能补偿全部偏心。
- [A/B 汇总](EvidenceR2/summary.csv) 中每组 960 帧。B 的 40 帧无效、60 帧单指域外、860 帧域内全部实际执行，数值回退 0。域内覆盖 100%，按全部有效请求计算为 860/920。前 480 帧留出段的 263 个中间开度样本，平均绝对误差 A 为 20.9399 mm，B 为 0.3066 mm。首轮 B 为 0.3048 mm，本轮略增 0.0018 mm。B 最坏开度误差 0.6243 mm 在帧 1，最大平台标准差 0.0617 mm，P95 映射耗时 198.2 µs。仅为本机合成试验。严格验收 0 项违规，12 个 Python 正反测试通过。
- B 没有实际执行的伪样本在旧工具退出 0，误差 129.8829 mm。严格模式退出 2，列出 2,191 条违反规则的记录，多条可能指同一帧。反例仅在 EvidenceR2/repro/never-B。预期缺测帧 430–439、450–459、910–919、930–939，域外 850–909。失败明细见对应 failures.csv。
- 同一份合成 26 点右手输入同时供两套回放读取。原双臂回放和 G2 分开运行，按试次、帧号、时标和原始点对齐 240/240 帧。最大输入差 0.000046 mm 以内，原模型可见，机械手 240 帧均使用 B。原手比较骨骼指尖，G2 比较代理球表面，零位与初始延迟不同。此对照不测两种模型的动作精度或实时同步。
- points.jsonl 有两段 250 ms 合成失效，恢复目标的最大通道差分别约 0.923、0.252 rad。目标差可能包含失效期间手势变化，不等于反馈瞬移。未来授权采样需分别评估不同手型、遮挡、快慢开合、误触、丢追和恢复，不能从合成结果外推。
- Windows 1280×720 和 1920×1080 各实跑 10 幅画面。Android ARM64 只构建并查包，未安装、未连接头显或灵巧手。头显操作见 [使用说明](README.md)。还需双眼可见与重定位、失追恢复、暂停切后台、保存文件回读和真机帧率测试。旧自定义标定若缺稳定窗证据需重采。

## 证据与复现

仓库 Tools/InspireG2/EvidenceR2 保存 XML、逐帧表、构建摘要、代表截图及 synthetic.zip。XML 中本地路径已替换为占位符。桌面交付的 Results/InspireG2 另含原始 XML、日志、完整分辨率截图和未压缩合成数据。Sources 保存源码差异、增量 Git bundle 和模型来源。使用现有基线仓库验证 bundle，不要直接覆盖现用分支。

先按 README 运行 Unity 测试并执行 StrictReview 中的严格模式命令。下列命令从仓库根目录运行，使用 README 提供的 Invoke-G2Editor。共享测试运行前先生成 shared-input.jsonl。独立运行的首次合成回放使用同一组未改动的裸手测试代码，最终重生成的 G2 侧输入通过对齐校验。预览开关跳过额外皮肤交叉分析，不影响骨架回放与坐标输出。

```powershell
$d = 'Results/InspireG2'
$tool = 'Tools/InspireG2'
$model = 'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json'
python -B "$tool/check_contract.py" "$d/contract"
python -B "$tool/verify_record.py" $model "$d/points.jsonl" "$d/sample.jsonl"
python -B "$tool/session_metrics.py" "$d/points.jsonl"
python -B "$tool/session_metrics.py" "$d/contract/ok.jsonl" --truth "$tool/intent-example.jsonl"
$env:NEURALIFE_CONTACT_REPLAY = "$PWD/$d/shared-input.jsonl"
$env:NEURALIFE_CONTACT_REPORT = "$PWD/$d/shared-hand.csv"
$env:NEURALIFE_CONTACT_PREVIEW_ONLY = '1'
Invoke-G2Editor '-buildTarget Win64 -runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.HandContactReplayTests.ReplayRecordedHandContact -testResults Results/InspireG2/shared.xml -logFile Results/InspireG2/shared.log'
Remove-Item Env:NEURALIFE_CONTACT_REPLAY,Env:NEURALIFE_CONTACT_REPORT,Env:NEURALIFE_CONTACT_PREVIEW_ONLY
python -B "$tool/check_shared.py" $d
```

录制契约 v2 的 feedback.valid 为假时，角度必须为空，八区全部 missing，不得有有效接触、到位、对夹或包覆。有效包必须在输入时间前 150 ms 内，允许向未来舍入 0.1 ms。模拟几何按 URDF 基座坐标存米，关节存弧度，时间存秒。CSV 每帧第一个通道行保存结构化注记及接触几何，避免重复计数。离线意图示例故意放入一次误触和一次缺报。只有独立标签、来源和时钟匹配时才算延迟及拒识，未输入脑电或真实机械手数据。当前没有真实厂商日志字段和单位定义，不作臆测转换。
