# 鹅湾接入候选 · 2026-12-29

D 的独立工作树为同级 GooseD，分支 feature/goose-breakfast-1229，采样时 HEAD 为 71da17f29f2a0d90ef6614ad9d1637a9a5cf5ef6，Unity 2022.3.62f3c1。早餐、外部取消、W02 侧别和相关测试均来自未提交快照。source.txt 记录当时的 Git 状态。manifest.csv 逐项保留来源和接入后 SHA-256。请沿用这份固定快照。D 后续修改需要重新复核。

- 只导入 paths.txt 选择的 121 个路径。Generated 场景、全局 XR、旧日常任务和其他项目均排除。保留 49 份 .meta，remap.json 为空表示 GUID 扫描无冲突。只整理了 Unity 新建 .meta 的行末空白。当前候选未推送。
- A 的 BareHandTrackingSource.cs 增加动态帧的接收时刻，开放程序集内的时间常量。保留 A 原有采样、失追和中断记录。TrackedDesk.cs 提取 D 的 Contact、几何和碰撞判断，排除另一个日常任务套件和输入宿主。W02SphereGrip.cs 复用这一接触算法。左右手 W02SphereGripTests 仅调整几何类引用。原 W02 私有代理的碰撞方式不代表桌面物体抓取或头显已验证。
- Roslyn 读取 Opt 的 Bee 响应文件和程序集引用，输出单独保存于 compiler。裸手运行库与测试、经典运行库与编辑器及测试、早餐运行库与编辑器及测试 8/8 通过编译。离线 .NET 同条件报告见 offline/offline.log，早餐 18/18 合成路径覆盖三个布局、两侧和三个种子，972 条断言另有 96 条事实输入断言，DockChecks 通过。Unity 原生和人工效果需分项核对。
- 整合负责人确认 Opt 空闲后，从工作区根运行 `python -B A-Verify-1229-1008/DReview/apply.py --apply`。默认只检查。脚本拒绝其他分支、待写路径已存在、追踪源已变更、GUID 重复和内容摘要不匹配。不会清理或提交文件。若 D 更新，显示差异提示并保持本次快照。
- 场景名 GooseClassic 和 Breakfast 供桌面互跳使用，分别安装 GooseCove.Sorting.GooseTable 和 GooseCove.Breakfast.BreakfastTable。D 最新构建器采用固定种子 74，记录事件，关闭自动射线。经典独立原条件比较仍按 ClassicAdapter.md 中的种子 73。首个鼠标早餐默认第 2 关拨盒，N 切换、R 重开、H 提示、Esc 暂停。第 5 关 D 键仅模拟驻车。
- 当前 D 的第 5 关场景默认 Layout.Clear。联动车桌若要验证拨盒，须显式选 Layout.Blocked。A 需把同一局的 C 许可按单调秒送到 ReceiveDock，再送同一物理步的最终事实。位置须为桌面局部坐标，姿态原点在物底，杯 ID 601、盒 ID 603。接触时限小于 45 ms，移动连续性不超过 150 ms，落稳确认 240 ms。中止、失追、许可撤销先于计分。详细约定见 candidate/Tools/GooseCove/Docking.md 和 candidate/Assets/GooseCove/Breakfast/Runtime/BreakfastFacts.cs。

