# E50 停车与取杯对照

先为这一轮 Unity PlayMode 指定独立的 `NEURALIFE_CHAIR_REPORT` 目录。至少运行 `Neuralife.Wheelchair.Tests.IndoorTests.E50ParkingGeometry` 和同类下 `E50CenterProbe` 的四个参数。等待 Unity 关闭日志后在 E50 工程根目录执行下列命令。仅依赖 Python 3.10 或更高版本的标准库。

```powershell
python Tools/E50Parking/parking_report.py "../E50-C-1229/Candidate/Evidence"
```

打开该目录的 `parking.html`，或单独查看四张 `parking-*.svg`。脚本仅更新这五个输出文件。需要保留旧图时用新证据目录。页面内的相对链接指向同一目录下的 CSV，原始试次和输出都留在本机。

## 证据与判定

- `parking.csv` 的 125 行来自姿态注入，网格偏移使用厘米和度。停车层读取 `dock_geometry`，假设已停稳。可见层读取初始布局下的 `visible`，占用另列。可达层要求中杯起点与 B 杯垫静置终点同时可达。每层独立计算，页面首行给出三者交集。
- 第四层只展示完整驾驶试次能证明的结果。本轮格点均未执行真实连续输入，保留 125 个空格。下方独立列出 `Approach/center-385` 至 `center-388`。初始直行步数是试次编号，停车位姿取 `frames.csv` 中进入桌面且已停稳的首帧。没有插值、就近填色或把单杯与偏移瞄准变体混入原条件。
- 以 `events.csv` 为主，三个独立物体 403、404、405 要分别在指定 A、B、C 垫上产生 `cup_placed`，允许错放后纠正。要求正常离桌后依序出现 `drive_enabled` 与 `post_table_motion`。同时核对帧表的锁车、三杯计数和授权后倒车位移。若可达保护按预期触发，其回归断言可以通过，三杯结果仍为未完成。
- 试次的 `session.json` 用于核对版本、模型、输入及目标一致性。遇到缺格、重复会话、丢帧、不同软件配置或注入姿态带有完成结论，脚本会报错。几何表无会话 ID，请始终使用同一次运行的完整目录，不能跨版本拼接。结果只反映 Unity 合成输入，真实设备标定与头显验证另行记录。
