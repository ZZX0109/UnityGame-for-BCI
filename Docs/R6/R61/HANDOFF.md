# R6.1 交接

## 当前交接 · 2026-12-28 02 时

[本轮实测与命令](NATIVE.md) · [实验冻结清单](native/frozen.json) · [测试核对](native/checks.json) · [Unity 原生方块操作](UNITY_ACCEPTANCE.md)

起点 58f11c2，最后全量回归代码 cf217ab0a66ec37b160f9188a6c1c61c072b690f。远端原分支 r6/six-modules，交付提交完整 SHA 见会话回执。只有一个开发者进程负责，耗时试验使用本地多进程。无合并，无 R7。上次记录中的 CONTACT 是历史结果。

- D16 的 2a1e072 与 b6d04c9 分别对应指尖几何和横向反馈。两个主实验对照均可用原命令复跑。新指尖不适用于默认低摩擦路径。下一项应先复现 132134 的失败，并测量实际指尖半径、触点间距、台面离隙、力与采样抖动。
- E13/E16 的 985dc6e 与 2509fb6 对应已知地平面和训练扩充。需要经授权的不同人的坐姿伸手、转身和步行同步记录，含时间戳、手侧、置信度、场地标定、身高臂展及相应隐藏点真值，继续按主体隔离评估。不要用留出误差直接调权重。
- U 的 bdf5433 与 deff29f 对应 C# 执行器、Unity 原生双指方块及五个 PlayMode 测试。先跑原版 Unity 2022.3.62f3c1 的 NativeTransferTests，再用 131008、131013 和 131039 输出 CSV。没有编辑器、许可证、Windows 构建或 PICO 验收记录。不能把 SAPIEN 成绩填入这些空项。

恢复时从仓库根执行 git status -sb、git ls-remote origin refs/heads/r6/six-modules 和 python -B Tools/R6/check.py --preflight。仿真复核按 NATIVE.md 的命令使用仓库外新目录。要回滚时，先保留未提交工作，按 git log 逆序用 git revert 创建逆向提交。先移除依赖方，再移除被依赖项。例如先 deff29f 后 bdf5433，先 b6d04c9 后 2a1e072。不要强推或改写历史。

## 历史交接 · 2026-12-28 零时

[第三次续作实测与复现命令](CONTACT.md) · [逐批验收](contact/audit.json) · [重复运行一致性](contact/repeat.json) · [Unity 现场复核](UNITY_ACCEPTANCE.md)

本轮起点 7527ae3，最终代码 fe64a8747db6212e8f6233e08422cbf32f78fdf9。已推送到 r6/six-modules，文档提交见会话回执。光滑低摩擦原分布达到 85% 工程线，重物专项 541/600。极滑光滑重物 0/600。另造带凸缘训练物，极滑重物 310/312，仅接受该几何的结论。三四点留出世界误差 121.73/87.16 mm，仍不达标。五套新增跨端检查 215753 步，Unity 编辑器、Win64 与 PICO 未运行。

**最快验证**　打开交付包 grasp-review.html，先看重物恢复和新增失败，再比较光滑极限与凸缘支撑。公司电脑上先开隔离实验场景，跑 Tests，B Tools 开 6 DOF，D Grip 开 Key roll，C Towel 切换网格。按 UNITY_ACCEPTANCE.md 导出结果。禁止连接真实执行器。TransferPilot 是仿真控制核，尚未绑定 Unity 物理后端。

**下次恢复**　在全新目录运行。前两条用 Python 3.12，最后一条 PB 指向 Python 3.11 和 PyBullet 环境，须有 .NET 8。预期 X05 两臂 early_closure，Guard 和闭环跨端分歧为 0。

~~~bash
python -B Tools/R6/r61.py replay --task X05 --seed 65000 --report ../r61-resume-contact
python -B Tools/R6/finger_parity.py ../r61-resume-guard guard
"$PB" Tools/R6/transfer_parity.py ../r61-resume-transfer confirm
~~~

优先复核 123385 的回程超限、122174 的接触裕量、14_20 前屈转身和 14_06 的六点腕偏差。需要独立实物抓取力与滑移同步标注、头腕骨盆双踝同步全身真值、真实手部接触位置与时延。回滚可先关 6 DOF、Key roll，毛巾用 7×7，Python 选 Travel 或原分支已有的接触算法。撤代码时从新到旧按提交依赖逐一检查，禁止改写远端历史。

## 历史交接 · 2026-12-27 20 时

从 e6db6a9c9a0b07ba0bcadc964ec50488132d1326 起，末次被测、推送且远端核实的实现是 f95c20bc03c473ea1df6f628646986fbc640273d。同分支 r6/six-modules，完整交付的文档提交在会话回执核对。先看 [八项结果](DEEP.md)、[运行记录](PROGRESS.md)、STATUS.csv。下次先检查本地与远端差异、有无在跑实验和已生成目录，再从仓库根执行以下命令，目录必须为新路径。

~~~bash
python -B Tools/R6/r61.py replay --task X05 --seed 65000 --report ../R61-resume-new
python -B Tools/R6/page_parity.py ../R61-resume-pages
~~~

第一条两臂应在 2700 ms 以 early_closure 停止，第二条应复核双翻、触边重试、失追后 0 步继续执行。最快演示是打开 grasp-review.html，选重物恢复、再选新增失败。回到公司按 [验收步骤](UNITY_ACCEPTANCE.md) 跑 Editor、Win64 与 PICO，先隔离测信号丢失和停止。未启动真实执行器。低摩擦、极滑和三四点均保留未达标。A12 仅在旧集显示分型数值达线，无独立泛化结论。实录全链仍 0/5。请勿将合成的开锁结果当作患者效果。

回滚先关 Two sheets、Two-way、Deformable annulus、3D contact solver 等对应开关。仿真保留 Brake 和旧解算器。需撤销代码时在干净树检查 git log --oneline e6db6a9..HEAD，逐项检查依赖后由新到旧 git revert 单个提交再回归，不重写历史。无自动合并。

## 历史交接 · 2026-12-27 19 时

本次从 ca504753b7fca4909fa0d9427cc5140e39e51fea 继续。已测试和同步的末次代码为 8a8e3653107c104c013311bb17133ed99f22fe7d，当前分支 r6/six-modules。测试、算法差距与回公司所需资料见 [续作清单](FOLLOWUP.md)。清单提交的 SHA 以会话回执为准。未合并。下次先核对工作树、远端 SHA、STATUS 和 PROGRESS 末两条，再从仓库根执行以下命令，使用新的报告目录。

~~~bash
python -B Tools/R6/r61.py replay --task X05 --seed 65000 --report ../R61-next-65000
python -B Tools/R6/review.py ../R61-next.html --followup --verify
~~~

第一条预期两臂均在 2700 ms 提前闭合。第二条复盘 16 个合成场景，同事也可以直接打开交付的 key-review.html，选「拇指压入 · 失败」并切换同刻对照。可操作命令、实录输入和旧失败复现见 [续作清单](FOLLOWUP.md)。Unity 按 [操作手册](UNITY_ACCEPTANCE.md) 运行。下一项优先核对 PICO 腕部、真实握持意图和连续放回记录，暂不签收实物接触精度。不要连接执行器。

撤销可关闭 --trim、--settle、--track-axis、--ramp、--relief、--net 和 --pickup-ui，F 可关掉 Coupled shoulder + elbow。需要完全回到历史代码时，在干净工作树先检查 git log --oneline ca50475..HEAD，按实际依赖从新到旧用 git revert 创建独立撤销提交，不重写历史。复现旧统计优先使用对应的代码 SHA 与冻结配置。

## 早期交接记录

只继续 r6/six-modules。先读 STATUS.csv 和 PROGRESS.md 最后两条。先看 git status -sb 和 git ls-remote origin refs/heads/r6/six-modules。首次读取远端 7b52d06，接纳 R6 尾批的 e09b7e7 后开始。**被测和已同步实现 0eb3af6e696c3d6ee212e7ec347e9ee4d29b12a1**，首批统计与验收步骤见 eb2ef96，实录持续监测为后续新增。最终报告提交以会话回执为准。未合并。第 1 次检查在 15:36:46 +08 读钟，长批次都已落盘，无需重启。

从仓库根目录执行，使用全新报告目录。环境见 [BASELINE](BASELINE.md) 和 [测试环境与各 ID](evidence/tests.json)。需要 Python 3.12、NumPy、SciPy、scikit-learn、Playwright、Chromium 和 .NET 8 SDK，PyBullet 对照单独用 Python 3.11。恢复的第一条行为验证命令如下。

```bash
python -B Tools/R6/r61.py replay --task X05 --seed 65000 --report ../R61-resume-65000
python -B Tools/R6/check.py --all --report ../R61-resume-check
python -B Tools/R6/r61.py demo --task X05_key_unlock --source synthetic --coupled --report ../R61-resume-demo
```

65000 的原始两臂应在 2700 ms 提前闭合中止。演示输入 run、off、on、early、retry、open、stop 417、recover、regrasp、quit。见 [验收路线](UNITY_ACCEPTANCE.md)。优先在指定 Editor 检查程序集、播放和独立构建，再去现场。外部人体记录、模型许可和 SDK 见 [数据登记](DATASETS.md)。

回滚实验条件可关闭 Exo、Plan、Center、重抓与制动，或回到旧 lab.py 操作。需要撤销代码时先在干净工作树按 git log --oneline e09b7e7..HEAD 从新到旧检查依赖，使用 git revert <独立提交>，保留历史并重测。期间不改写历史，不碰主分支。各确认批次使用各自冻结实现，只重放指定版本，不用当前版本覆盖历史证据。

## 复现索引

先看 [结果](RESULTS.md) 和 [失败复现](FAILURES.md)。STATUS 中“离线通过”仅覆盖该行已运行的离线入口。M06 为离线交付核对。A15 与 E15 的运行界面、U11–14 和所有现场项目仍待验。当前实现关闭了实录输入单次脉冲长期维持的问题。原 4 号误触样本仍保留在 day.json。禁止用脚本替代缺失的实测后半段。

命令从仓库根目录执行，目录名可换成新的兄弟目录。缓存组织见 DATASETS。各命令保留其打印的代码版本。新目录的 mkdir 如已存在请换名。

```bash
python -B -m unittest discover -s Tools/R6 -p 'test_*.py' -v
python -B Tools/R6/check.py --real ../R61-cache --report ../recheck-real
python -B Tools/R6/core_check.py --syntax
python -B Tools/R6/r61.py parity --report ../recheck-parity
python -B Tools/R6/legacy.py ../recheck-legacy.json
python -B Tools/R6/historical.py ../recheck-history.json
python -B Tools/R6/sparse.py ../R61-cache ../recheck-pose.json
python -B Tools/R6/mask_audit.py ../R61-cache ../recheck-mask.json
python -B Tools/R6/temporal.py ../R61-cache ../recheck-emg
python -B Tools/R6/features.py ../R61-cache ../recheck-features.json
python -B Tools/R6/r61.py compare --config Docs/R6/R61/dev.json --report ../recheck-dev
python -B Tools/R6/r61.py compare --config Docs/R6/R61/frozen.json --report ../recheck-main
mkdir ../recheck
python -B Tools/R6/fabric_study.py ../recheck/Cgrid grid
python -B Tools/R6/fabric_study.py ../recheck/Ctest confirm
python -B Tools/R6/coupled.py ../recheck/Ftest confirm
python -B Tools/R6/transfer.py ../recheck/xd diagnostic
python -B Tools/R6/transfer.py ../recheck/xtest confirm
python -B Tools/R6/transfer.py ../recheck/landtest land-confirm
python -B Tools/R6/finger_plan.py ../recheck/searchtest confirm
```

重算边界表时，在 Tools/R6 通过 Python 运行以下代码。

```python
from pathlib import Path
from socket6 import boundaries
from bench import write
write(Path("../../../recheck-boundaries.csv"), boundaries("key")+boundaries("driver"))
```

Unity 会话的回放用本地文件。旧 lab 命令 `python -B Tools/R6/lab.py B key --save ../demo-key.jsonl` 依次输入 auto 和 quit，生成带编号的文件。用 `python -B Tools/R6/lab.py --recompute ../demo-key-0.jsonl` 验证 8 帧。原始数据和模型只留在本地。连续实录的新结果位于 recheck-emg/day.json 的 sustained_door 和 monitored_combo。

竖直复验请以独立 Python 3.11.18、NumPy 1.26.4、PyBullet 3.2.7 运行下方前两条，再切回主环境执行最后一条。

```bash
python -B Tools/R6/pad_transfer.py ../recheck/pbold legacy
python -B Tools/R6/pad_transfer.py ../recheck/pbtest confirm
python -B Tools/R6/ledger.py ../recheck-main ../recheck ../recheck-scores
```

## 从交付包直接复核

把 evidence.zip 解压到仓库外的 ../R61-evidence，执行下列命令。原始合成批次各自带 SHA，不能用新的时间和版本号要求重新仿真逐字节一致。直接从归档重建应逐字节相同。

```bash
python -B Tools/R6/ledger.py ../R61-evidence/R61-holdout ../R61-evidence ../verify-ledger
git diff --no-index ../R61-evidence/ledger ../verify-ledger
```

ledger/trials.csv 为 7,100 条策略记录，ledger/files.json 记录 2,101 个输入文件的散列。paired-traces 有 5 组制动前后重放。key-review.html 使用 71004 的八条合成轨迹，无需服务器。SHA256SUMS 供包内文件核查。

首次确认 B/D/X 由 672e3fc 执行，C 与 F 分别 ae4cd4d、6abd6eb，PyBullet 9941e06，耦合 827cec6，指位 3382a6f，制动 98a29e8。当前命令用于回归。a812655 把带角度退回改为下令前拦截，因此 77098 失败原因会变化。新批次若要作盲测需再冻结独立输入，不能改名复用。
