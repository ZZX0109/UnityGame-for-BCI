# 鹅湾收纳社 · E50 V2.1 车旁版

[启动 Windows 版](../Start-E50-Breakfast.cmd) · [逐项操作卡](../../GooseLink/Tools/GooseCove/E50Breakfast.md) · [初始相机](Entry/WheelchairIndoor.png) · [推盒](order-blocked.png) · [双件第一杯送达](order-pair.png) · [原版回退](../Start-E50-Breakfast-StationWin3.cmd)

1. 打开后确认 E50 预览，鼠标对准右杆帽按住左键，出现 GRIPPED 后向上拖。车尾过门后右转，在桌前松杆。
2. 出现 DOCKED 后按 B 单杯、K 推盒取杯、L 先咖啡再吐司。指针对准圆垫或方垫再放手，等物件落稳。双件第一件落稳后仍锁定。
3. Esc 中止，松键后空格重新驻车，再按对应键开始。完成后必须回中重新握杆才能离桌。C 键是原取杯。仅限本机仿真。

## 构建与来源

Unity 2022.3.62f3c1，工作树 GooseLink，feature/goose-station-1229，源码 02dc8841895addb4a2cd080ae12b9115eb3fd0b3。唯一场景为 Assets/Neuralife/Wheelchair/WheelchairIndoor.unity。Windows/GooseStation.exe 的构建 GUID 为 42b1534990ac41b288aeb54d5e399ca1。[构建日志](build.log) · [程序集和文件摘要](Delivery.json) · [交付前远端核对](heads.txt)。

- [基线](before.txt)为本地与 GitHub 车旁版 9f674c38。a807d748 在该分支同步了 [E50 V2.1 专项](https://github.com/ZZX0109/UnityGame-for-BCI/commit/317aa9990f4dab7499db6002f538f2d6929a07fa) 从 7c639b0f 起 6 个提交涉及的全部 24 个文件，包括 Atlas 驾驶近裁、Iris 视野、数据对齐及测试。逐文件核对相同，未合并分支。
- 56d0d377 复用 A 的 [IStationStep 回调](StationStep.patch)。与 E50 原版相比，轮椅运行时只增加这 8 行。先检查许可再结算，原 C 取杯保持独立。共享工程 Opt、E50 工程和 GooseD 未改。
- 02dc8841 增加 K、L 两种订单及独立编辑器入口，补齐中文指引、键鼠和重进测试。[变更清单](Changed-files.txt)。原项目的两份 OpenXR 设置和 ProjectSettings.asset 为本机 [Unity 自动序列化差异](Unity-local-settings.diff)，另有 R5Rehab12 生成材质，均未提交。包锁未改。本次 3 个本地提交未推送。

## 验证结论

| 检查 | 结果 |
|---|---|
| [旧版定向复测](baseline.xml) | 14/14，全都在新版复验 |
| [EditMode](chairEdit.xml) | 29/29，含上游全部 29 项 |
| [PlayMode](final.xml) | 131/131，0 失败、0 跳过。上游轮椅 114 项、早餐场景 6 项、车旁往返 7 项、快捷键 3 项、连续重进 1 项。旧版 14 项含在总数内 |
| [启动检查](Start--check-goose-entry.log) 和 [场景核对](Start-nlSmoke.log) | Windows Direct3D 11 加载 E50、桌面及早餐入口。相机 1、缺失组件 0。没有驾驶授权或活动订单 |
| [合成联动事件](final-traces/report.json) | 20 局中 4 局有效完成，16 局为专门安排的中止和失效场景，其中 10 局用于连续重进。无重复确认，不能当作真人完成率 |

[联动日志](final.log)中，单杯及推盒各确认 1 件，双件确认 2 件，失焦、持杯过期及落稳前过期均为 0。双件第一杯后断开保留 1 件，未完成整单。驻车锁定时轴心保持 (1.47302, 0, 4.50130) 米，复用同一相机，Atlas 驾驶近裁 75 mm，入桌 35 mm，退出恢复。双件完成后验证重新握杆、重新授权、随后仿真倒车的顺序。

本次没有启动实体控制。Windows 缺少可用的 OpenXR 运行时，桌面模式可启动。人工操作、手部接触、PICO、实车和舒适度未验收。当前为鼠标抬升练习，未接入 B 的实时辅助。车旁适配与 A 的统一候选分别交付。
