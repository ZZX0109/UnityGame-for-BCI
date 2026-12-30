# D · 鹅湾早餐与虚拟手联动

2026-12-29　E50 V2.1 车旁版　·　[启动游戏](../Start-E50-Breakfast.cmd)　[操作卡](../../GooseLink/Tools/GooseCove/E50Breakfast.md)　[逐单记录](weekly-audit/audit.html)　[与 A 的差异](A-compare.md)

**最短复测路径**　虚拟轮椅在桌前松杆，等 DOCKED 后按 L。放稳咖啡看到 1/2，松开左键按 P，暂停后再次按 P 继续送吐司。若按 Esc，中止单会保留一次确认。松开按键，按空格重新驻车，等 DOCKED 后按 L 从 0/2 开始。

![双件单暂停画面](weekly-paused.png)

## 三种订单

共同前提为 E50 停稳、未持杆、驻车许可有效、指针在窗内且左键已松开。桌前仍在驻车计时或左键已按住时，订单不会创建。进行中保持驾驶锁定。以下为合成输入回归，毫秒值仅供复查事件顺序。

| 订单与布局 | 失败时发生了什么 | 如何重试及成功条件 | 本次事件 |
|---|---|---|---|
| [B 单杯](weekly-audit/audit.html#run50) · 5 Clear | 快点记 early，放到方垫记 wrong_area 并归位。另测落稳前撤权，0/1 中止 | 重新按住咖啡，抬起后移至圆垫再松开。连续落稳 240 毫秒确认 | 3 次尝试，2 次失误，1/1，用时 1046 毫秒 |
| [K 蓝盒](weekly-audit/audit.html#run1) · 2 Blocked | 蓝盒未动和仅右移 14 毫米时取杯都记 blocked | 右推超过清障线再取杯。本局移至 151 毫米时解除遮挡，送到圆垫 | 3 次尝试，2 次失误，1/1，用时 1202 毫秒 |
| [L 双件](weekly-audit/audit.html#run13) · 3 Side | 先拿吐司记 wrong_item，送过咖啡再拿杯记 duplicate，进度仍为 1/2 | 先送咖啡，再送黄油吐司至方垫。最后一件落稳才交单 | 4 次尝试，2 次失误，2/2，用时 1484 毫秒 |

[单杯落稳前](weekly.png)　[蓝盒遮挡](weekly-blocked.png)　[双件 1/2](weekly-pair.png)　[无失误单杯](weekly-audit/audit.html#run53)

## 双件中止、重开与原单恢复

两局来自[同一个车旁会话](weekly-evidence/a05817b3578346838994ecd55cf24e61/station-index.ndjson)。D 的每局时间从 0 重新计算。C 的序号单独列出，两条时间轴不能直接相减。

| 订单 | D 相对时间（毫秒） | 事件与进度 |
|---|---:|---|
| [第一局](weekly-audit/audit.html#run48) · 许可 1 | 0 → 375 → 535 | 接单、松杯、开始落稳，仍为 0/2 |
| 第一局 | 775 | 咖啡确认 1/2，随后 Esc 中止。C 第 1 条进入，第 39 条取消。无第二次确认 |
| [第二局](weekly-audit/audit.html#run49) · 许可 2 | 0 | 重新驻车后接单。新订单通过 retryOf 关联第一局，进度和失误均清零。夹具向旧订单发送迟到松手，新局未计分 |
| 第二局 | 776 → 796 | 咖啡确认 1/2，按 P 暂停 |
| 第二局 | 796 → 1236 | 暂停 440 毫秒，按住吐司 20 帧未增加尝试。再次按 P 恢复，保留 1/2 |
| 第二局 | 1556 → 1716 → 1956 | 松开吐司、开始落稳、确认 2/2。C 第 40 条进入，第 138 条正常退出。有效操作 1516 毫秒，失误 0 次 |

每次拒绝或当次操作取消计 1 次错误。归位和订单中止本身不重复累加。失去许可导致持物取消也会记录，需要按原因区分。计时和计数随动作写入 JSONL，终态汇总写入同名 result.json。

## 故障检查

| 注入情形 | 拿起前 | 持物中 | 1/2 | 复核要点 |
|---|---|---|---|---|
| 失焦 | 中止 | 中止 | 中止 | interrupted，恢复后先经过无效采样，再重新驻车 |
| 鼠标移出窗口 | 中止 | 中止 | 中止 | tracking_lost |
| 整单超时 | 中止 | 中止 | 中止 | timeout，测试时限缩短到 1.2 秒，游戏为 120 秒 |
| 驻车许可撤销 | 中止 | 中止 | 中止 | dock_lost，另测 P 暂停时撤权仍中止 |
| 会话标识过期 | 中止 | 中止 | 中止 | dock_lost |
| 许可轮次过期 | 中止 | 中止 | 中止 | dock_lost |
| 重复按下 | 中止 | 中止 | 中止 | ambiguous_edges，未把两次输入合成一次交付 |
| 松手间隔 170 毫秒 | 无加分 | 当次抓取超时 | 保持 1/2 | 订单仍锁车，最后用 Esc 结束 |
| 松手样本已过期 50 毫秒 | 中止 | 中止 | 中止 | stale，另测 B 在 45 毫秒边界拒绝 |

另测未驻车、尚未停稳、左键未松开，接单入口均拒绝，不产生订单。连续 10 次重入时轮流选择 B、K、L，后 9 局逐次注入上一局的按下。每局用新许可和新订单标识，摄像机数量、车轴位置、桌面标记均恢复，未出现误计分或意外驾驶授权。见[第 10 局](weekly-audit/audit.html#run34)。

## 验证范围与交接

- [PlayMode 143/143](full.xml) 含 29 项早餐测试，[EditMode 29/29](edit.xml)。[审计工具](../../GooseLink/Tools/GooseCove/StationAudit.md)的 9 组测试通过。[最终数据](weekly-audit/audit.json)按 19 个会话核对 54 组操作、结果与驻车记录，单一终态，0 处异常。35 局另有迟到输入拒绝断言。Synthetic 54 单，Mouse 0 单，External 0 单。5 单完成，49 单为主动中止或故障测试。该分布不代表玩家完成率。
- [虚拟手只读计分](../../GooseLink/Tools/GooseCove/HandShadow.md)复用单杯放置规则，[32 个合成样本](Hand/fixtures.json)的预期判断全部符合，2 成功、3 失败、27 未知。[现有样本一](Hand/free-033005.shadow.jsonl)和[样本二](Hand/free-065437.shadow.jsonl)均为 SyntheticDesktop，每段有 1 次开始、94 帧持有、0 次释放、1 次绑定中断。缺少主动松手、桌面坐标下的杯底支撑和连续落稳，两份均判未知。尚未验证真实抓放，正式鼠标计分未改由虚拟手接管。
- [启动检查](Start---check-goose-entry.log)确认无驾驶授权、无自动接单。[场景检查](Start--nlSmoke.log)为单相机、未发现缺失组件。[入口截图](Entry/WheelchairIndoor.png)只含相机层。本机缺少可用的 OpenXR 运行时。Windows 实际操作、头显及真实手体验未验，未连接实体运动控制。
- 本地 `feature/goose-station-1229` 的 `5fb7dae2`，沿用 E50 `317aa999`，本轮未合并、未推送。[远端核对](heads.txt)和[改动清单](Changed-files.txt)可供复查。[交付校验](Delivery.json)记录构建及文件摘要。保留[上一版 02dc8841](../Start-E50-Breakfast-V21.cmd)与[独立版](../Start-Breakfast.cmd)。原有 XR 设置、ProjectSettings 和 R5 自动生成材质留在工作区，未纳入提交。
