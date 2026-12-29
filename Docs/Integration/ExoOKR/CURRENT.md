# B 上肢与手部 · 离线交接

[人工操作卡](B_MANUAL.md) · [七入口](ENTRY.md) · [原验收](ACCEPTANCE.md) · [原复验](REPRODUCE.md) · [OKR](OKR.csv) · [参考](REFERENCES.md) · [设计](DESIGN.md) · [进度](HOURLY_PROGRESS.md)

唯一开发树 Dual，feature/exo-okr-offline。北京时间 2026-12-29 10:34:51。最近研发提交 663197b82b5cb6201dfd8b556ee17a50966d4805，本文档提交另计，git rev-parse HEAD 取当前值。08:35 只推送了请求的九项，GitHub 仍为 4f5927221f60ccb74f819f40d49795c87cc8b084。10:33 只读核对无变化。统一版 dd37fb1d 与其他分支未动。

- 启动同级 DualEvidence-1229-0834/Windows-4e26fee6/Neuralife.exe，或 Unity 2022.3.62f3c1 → Neuralife → 00. Project Dashboard → 外骨骼与遥操作。EX02 专项双骨架、EX03 独立杯代理、EX06 只读重算、EX04 RH5、EX05 七轴。EX01 可导出，EX07 为原样例。Windows 31 场景构建源码 4e26fee69ff20cb9425e59a010278cb4c88e0a8e。旧包仍在 DualEvidence-1228-1426/Windows-9b0f8f51。
- 本轮证据均在 DualEvidence-1229-0834。Python 3.12 固定 R6 依赖、.NET 8.0.34、PyBullet 独立 3.11。最近成功命令 python -B -m unittest Tools.DualTrack.test_b_signals。BEdit2 25/25。BPlay1 790bd024 定向 23/24，两项新增失败恢复，另有双手钢琴仍仅一个接触。旧全量 fullPlay 被环境更新中断，无 XML。BFullEdit 和 BSmoke2 尚无最终结果。首次 BSmoke 因预建截图目录退出 2。
- 先核对 BFullEdit、BSmoke2 和同版全量 PlayMode 的正式 XML，再以 12 月 28 日 allPlay2.xml 与最初 play1.xml 逐项比较。B1_experiment、B2b、B4b、B5b、B6 见最新小时记录。实际场景接触联接交 A。原始轨迹、许可网格与构建留本机。独立模拟未覆盖真人、设备及 XR 验收。
