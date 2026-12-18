# Neuralife R2 · 2026-12-18
只向 GitHub 独立开发分支发布。统一记录在 r2/pico-tasks 的 R2 目录，逐轮记录在 Reports/Progress。五项任务的软件关卡优先于 EEG 和设备仿真。没有控制硬件。

|领域|来源分支|基线|本轮分支|
|---|---|---|---|
|XR Hands|repair/rc-tracking|9fe67e65|r2/pico-tasks · TrainingReturn.apk|
|桌面|repair/rc-desktop|67ba4f3d|r2/desktop-tasks（r2/desktop-adl 仅作本地首次移植对照）|
|灵巧手|repair/rc-rh5、codex/rh5-arm-sim|e2d604c1、64d84f03|r2/rh5 d95e2960|
|手套|feature/glove-visual-desktop-1218、feature/glove-visual-vr-1218|7ea65078、52ce9088|r2/glove d75ab368、r2/glove-vr b2babbf6|
|EEG|codex/eeg-signal-simulator、feat/eeg-hand-replay|883b2378、f5e5c0a0|r2/eeg-intent ca02bf0e|

Unity 2022.3.62f3c1，Test Framework 1.1.33，XR Hands 追踪分支 1.4.3、桌面 1.4.0。四份补丁均在基线试应用成功。未合并分支。旧工作树的 HOI 证据与 XR 修改保持原样。
第一阶段软件关卡按功能回归放行。r2/desktop-tasks 460b3db7、r2/pico-tasks d842c167。真机、人标和零穿模仍未验收。目前桌面推荐 9525ff20，追踪推荐 ccdd6a02（TrainingReturn.apk）。第二阶段已完成分组实验与右手回放，第三阶段已完成离线模拟链，均保留失败边界。

## 12 月 18 日 16:39 定时复核
桌面倒奶当前源码 c0d59d09，沿用 9525ff20 接触门限，更新杯壶顺应性、出流与遮挡。其他四项与其余五个独立分支无本轮功能改动。未做人工、头显和硬件验收。

## 2026-12-18 18:35 定时检查
桌面推荐 e72eaaee（功能 649970a4），追踪推荐 8f1a00d9（本机 TrainingFlow.apk），离线 EEG 73805099。两套五项日常任务均有通过的软件路径，桌面持有侧仍有亚毫米重叠。头显、人工标注与设备只读数据待实测。参考 Reports/Progress/2026-12-18_18-35.md。

## 2026-12-18 20:40 复核
桌面 5fa13f21（功能 0e5086b1），追踪 03f1394b。正式倒奶输入得到 286 mL、零洒出。右手壶壁仍有轻微边相交。XR 追踪按回调时间控制记分，九组时钟夹具通过。人工 A/B、真实 PICO 帧时和设备反馈仍待验证。详见 Reports/Progress/2026-12-18_20-40.md。

## 2026-12-18 22:39
五项日常任务的桌面和追踪合成正例通过。球、长方体、圆柱双向交接均查到一次转交及最终释放。保留 200 项人工待测、圆柱松手后最大 1.94 mm 穿入及记录卡顿。未连接硬件。

## 2026-12-19 00:35
桌面交接的自由回落和转交时的物权已分开测量。圆柱两方向最深浅穿为 0.037、0.208 mm。追踪训练六组输入频率与手别组合通过。脑电回放增加来源校验，设备文件增加尾段断流检查。尚无独立人工标注或新增真机结果。

## 2026-12-19 02:44
桌面 3b04d860（说明 fb160ef2）通过合成双向球、长方体、圆柱交接与单手回归，分离期间停驱动。追踪 28aea56c 增加倾倒中的静默及恢复测试，沿用五项软件正例。头显人工对照、持有浅负距、物理步开销、真实脑电跨人结论与设备实测仍开放。详见 Reports/Progress/2026-12-19_02-44.md。
