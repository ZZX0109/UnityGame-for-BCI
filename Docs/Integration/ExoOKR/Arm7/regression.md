# 回归边界

- 启动基线的自动倒水在第 336 步失败一次，日志在 Startup/smoke.log。旧抓取和倒液源文件保持原样。06eea719 的 Smoke/smoke.log 为 31 个场景、0 个错误。一次未复现不能证明历史间歇故障已经消除。
- Play/results.xml 实际跑过 DeskExchangeEarlierBoxOpening、FixedAndFreeWristSameLanding、FormalPourTraceOnly、PourWithWristAndFingerInput。保留提前松手 406 步曾丢绑定的历史记录及固定腕 73 mm 的受阻反例。阴性测试通过表示仍能检出受阻。对照轨迹在 Play/pour-041122/events.ndjson。原来三次复测和失败起点见 ../B39-1230/Review.md。
- QA/drop.csv 与 drop-series.csv 用 BCup 做开关对照。立即抬高未掉落，但实际抬升只有 68.45 至 69.13 mm。确认握持后约 99.95 mm。10 秒、平移 20 cm、旋腕 45°、组合均保持。空中主动放开两路都在 3100 ms 标记 early_release，落桌张开正常释放。该代理不能替代真实物体所有权和头显测试。

52d3d5b6 复核见 RunPlay/results.xml，7 个 PlayMode 测试通过。倒液原始事件见 RunPlay/pour-043406/events.ndjson。发布脚本 FinalSmoke/smoke.log 为 31 场 0 错误。
