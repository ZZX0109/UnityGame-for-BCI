# R3 B · 2026-12-22 · 阶段同步

入口为 [模块版本](BRANCH_INDEX.md)、[构建产物](BUILD_INDEX.md)、[测试与复现](TEST_REPORT.md)、[风险](KNOWN_ISSUES.md)、[试用](PILOT.md) 和 [现场检查](FIELD_TEST.md)。同步只涉及 B 的五个开发分支，沿用已建立的 1710 名称。未建立重复或空分支。未修改主线、A、Game01–03。基线以首次从 GitHub 读取的 126 条分支记录为准。SDK 为独立 Git 历史。

- 已复查共享仓库 263 个工作树与独立 SDK，核对 R3 本地提交、协作目录、交接状态、检查点和构建记录。机器生成的 OpenXR、Android、锁文件和本机缓存未作为业务修复上传。
- 桌面 Win64 对应 b1a650e4。后续 ea74b0b2 修复试次一致性、时间窗和阶段统计。掌内专项采样在 PlayMode 测试中执行，不改播放器判定。原失效试次仍在受控归档内。
- R09/R10 整体发布已由三手分支实现。最新三手候选 71560545。EEG、W02 和两版 Eye01 保持各自工程边界。
- 剩余物理问题按逐步证据处理，先看换指和非球体回放。现场验证未进行。授权机的 STATUS、检查点、原始结果与文件摘要保留在本地。当前阶段的软件复查完成后不启动无人值守上传。

## A 只读依赖

[A 分支](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r3/a-analysis-20261221-1709) 已由 A 单独发布，B 复验使用以下固定提交。不修改或代发 A 的代码。仅运行 B 的评估导出和指标统计无需 A。查看器需 A 负责人提供以下提交的只读检出目录或获准的 Git bundle，保留整个 Tools/R3A 包，不能只取 exchange.py。可从已有授权本地仓库取出依赖，执行示例如下。使用独立 Python 3.12 环境，从 B 工程根目录运行。

```powershell
$pin = 'd46ec63d2ce842f33636d1585567492db7543a95'
$repoA = (Get-Location).Path
git fetch --no-tags https://github.com/ZZX0109/UnityGame-for-BCI.git refs/heads/r3/a-analysis-20261221-1709
if ($LASTEXITCODE) { throw '无法获取 A 依赖' }
$dep = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $dep | Out-Null
git -C $repoA archive --format=zip -o "$dep/a.zip" $pin Tools/R3A
if ($LASTEXITCODE) { throw '缺少指定 A 提交，请向 A 负责人取得该版本' }
Expand-Archive -LiteralPath "$dep/a.zip" -DestinationPath "$dep/pkg"
$env:PYTHONPATH = "$dep/pkg"
python -m pip install -r "$dep/pkg/Tools/R3A/requirements.txt"
python -c "from Tools.R3A.exchange import reconcile, verify"
$share = if ($env:NEURALIFE_R3_ROOT) { $env:NEURALIFE_R3_ROOT } else { "$env:LOCALAPPDATA/Neuralife/R3_20261221" }
python Tools/Assessment06/viewer06.py "$share/B/outbox/B1710-03" "$share/A/outbox/A1709-B03" "$dep/Trials.html"
```

依赖版本和两份经批准的快照需同时满足。没有快照时只看本机已生成的 Trials.html。原始 EEG、腕点、设备或个人资料不得进入 Git。

## 15:22 本地复测

当前桌面源码 3dbeb2a9，圆柱 30/30 详见 TEST_REPORT.md。球体五组复查 sphereI，三指旋转 tripodK，预设反例 presetL，掌内圆柱平移 cylO，共 8 项 6564 个固定步。球体检查三角面，圆柱检查顶点。另 6 项旧路径有穿入，圆柱两轴旋转、方块旋转、换指、指步、抓型切换。保留 cylM、cylN、tripodH、tripodJ 和 guardE 失败证据。下一步优先处理多指支撑面不可达。未在真人和设备验收，未发布。

## 16:16 掌内原输入复查

本地 d0d6a653 基线。26 组共 23676 个固定步完成逐行关联校验，另有 Python 11 项通过。旧 SlipDropRecovery 首次物权滞后为第 468 步，共 16 步，sphereI 同输入为 0。脚本现拒绝丢失或倒序的回放记录、错误的物权代次和接触掩码，独立保留执行器滞后用于测量。

CylinderRotationY 同输入 spinP–S 均未满足原 0.02 rad。spinQ 最高 0.01385 rad，顶点未见穿入，但第 805 步起丢失三指支持。spinS 首次不匹配为第 846 步。实验版没有进入默认路径，内部 repair1410/spinS/candidate.patch 留存。下一步在接近阶段检查三指与转轴之间的力臂和可用间隙，避免靠转动后纠偏。原六项仍待修复。

## 18:09 掌内圆柱 Y 轴

本地 5b8c6c28。原旋转、稳定各 60 条记录持续同一物权与三指接触，腕位移 0，最终释放。14 项回放现有 9 项通过对应几何抽查，余下 CylinderRotationX、BoxRotation、FingerTransferRegrasp、FingerGaiting、GraspModeSwitch。X 轴原动作断言通过不代表顶点无穿入。下一项核查 X 轴接近时哪个非目标部位先撞到端面。无新硬件结果，未更新试用包。

## 20:12 掌内圆柱复核

原输入 X 轴仍失败。783 步穿入，最深点均由非指端骨主导。直接移用 Y 轴约束后手指无法建立支撑，已隔离该候选。下一步拟合有限端面边缘并同时检查非指端间隙。Y 轴手物顶点检查仍通过，但物体最低点低于桌面参考平面最多 4.538 mm，桌面物理验收未通过。原场景有重力补偿并忽略桌面碰撞。没有改动运行时判定或设备，尚余 5 项手物几何及桌面约束待修。

## 2026-12-23 09:03 圆柱支撑

有限桌面实测确认 Y 轴回放的物体穿入桌面，385/1015 物理步，最大分离距离 4.533 mm。新增独立碰撞体观测。恢复碰撞后三组候选均未满足原转角和手物间隙要求，未并入运行时代码。下一步联合约束手指响应和桌面支撑，保留腕部上限。9/14 只描述手物抽查。未更新包，设备待验。

## 2026-12-23 11:09 三指与桌面联合约束

原输入候选 tableY4 保持 120 条旋转与稳定记录三指支撑。1019 步无检出顶点穿入或桌面碰撞体重叠，旋转仅 0.012799 rad，未通过原 0.02 rad 门槛。暂存实验补丁，未替换运行时。下一步检查支撑点法向速度和滚动投影对角位移的限制，保留三指支撑。桌面试用版未更新。

## 2026-12-23 13:09 圆柱 Y 轴支撑

已恢复本预设的桌面碰撞。tableY8 原脚本 1149 步未检出手物顶点穿入或桌面重叠，旋转峰值 0.028327 rad，旋转和稳定期 120 条记录保持同一物权与三指。保留原重力补偿，仅代表模拟回放。下项处理 X 轴接近时非指端冲突。其余四项掌内几何、人工及硬件验证未完成，未打包。
