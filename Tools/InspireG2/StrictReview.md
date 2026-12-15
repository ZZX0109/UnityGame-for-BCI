# RH5DG2 合成捏合验收

2026-12-15 审查报告列出的 RH5DG2_AuditCases.py 未在本机下载目录、桌面、文档或下载目录中的相关压缩包里找到。`audit_cases.py` 根据报告和 df4c7c6 中的公式独立重建。它保留旧版缺陷，以便每次重新生成反例。它不调用 Unity，不能代替 EditMode、PlayMode、真人输入或设备测试。

在项目根目录执行。需要 Python 3.10 及以上、NumPy 和已锁定的原始右手 URDF。先用 Unity 的 Compare 测试重新生成 ab.csv。失败样本使用全新目录，禁止混入正式数据。运行会写入或更新各自结果目录中的 summary.csv、audit.json 和 failures.csv。

```powershell
$u = 'Library/RH5DG2-source/right.urdf'
$dir = 'Results/InspireG2'
python -B Tools/InspireG2/audit_cases.py . --urdf $u --negative Results/G2NeverB
python -B Tools/InspireG2/analyze.py Results/G2NeverB $u
python -B Tools/InspireG2/analyze.py Results/G2NeverB $u --strict
if ($LASTEXITCODE -ne 2) { throw 'Expected rejection' }
python -B Tools/InspireG2/analyze.py $dir $u --strict
if ($LASTEXITCODE -ne 0) { throw 'Inspect failures.csv' }
python -B Tools/InspireG2/test_strict.py "$dir/ab.csv" $u
```

默认报告模式只计算统计并列出问题，状态固定为 REPORT_ONLY。旧版 ab.csv 缺少来源和输入哈希，允许生成报告，拒绝严格通过。带来源标记的非 SYNTHETIC 记录不能套用该合成时间表。资料中的 `method` 是请求，`mode` 是实际算法。summary.csv 中 `middle_mae_mm` 按请求汇总，以保留与旧结果的可比性。`middle_actual_B_mae_mm` 仅包含实际由 B 处理的中间开度样本，无此类样本则留空。有效率分母由测试输入时间表独立确定，不能依赖输出的 mode 值。

## 冻结验收范围

- A 与 B 每组 960 帧，按帧号和同一份输入快照的 SHA-256 对齐。哈希来自 Unity 记录的 UTF-8 JSON。配对检查只验证两组输入标识一致，不能独立证明采集来源。原始 URDF 必须匹配 G2Sources.json 的固定 SHA-256。
- 每 480 帧的 430–439 为遮挡，450–459 为断联，共 40 帧无效。850–909 的 60 帧为单指运动，B 请求应回到 A 并标记出域。其余 860 帧必须全部执行 B。数值回退、重复帧、缺段、错帧或有效状态不一致均拒绝。
- 前 480 帧中 460 帧有效，按生成曲线取 8–56 mm 间的 263 帧。B 的中间开度平均绝对误差 ≤1 mm，最大误差 ≤3 mm，有效 B 帧最大重叠 ≤0.25 mm。后半段每档最后 24 帧比较距 64、48、32、16、0 mm 的偏差，档均值偏差 ≤2 mm，相邻档至少下降 8 mm，各档总体标准差 ≤0.20 mm。
- 用独立原始 URDF 正向运动学核对两组关节与间隙。允许 1e−6 rad 的关节限位舍入差和 0.003 mm 的开度差。A 为直接角度对照组，仅检查格式、有效性、物理限位与复算一致性。开度改善门限适用于 B。
- 阈值是依据首轮合成对照设置的回归保护范围。三指任务、圆柱、真人手型及真实机械响应均不在上述精度定义内。失败明细给出具体帧或平台开始帧，全段失败的帧号留空。
