- **方块交接**　同组 12 项从 11/12 到 [12/12](sides12/tests.xml)，另有 [提前松手和双向方块](box15/tests.xml) 3/3。6 次换手各有三步接收支撑，主动释放后各 118 个双手配对物理步无负间隙。历史失败窗口在 [复测记录](回归核查.md)，不代表真人成功率。
- **生活任务**　[同批 8/8](adlFinal4/tests.xml)。瓶盖三圈提起 46.2 mm，49 次松手后 588 步无负间隙。切片三刀完成，土豆与刀柄各 12 步无负间隙。独立表面检查 50299 次查询，松手内侧点从 20397 降到 0。[右手松刀](adlFinal4/pinch/cut-skin-1531.png) · [左手松开](adlFinal4/pinch/cut-skin-1541.png)。持有期仍有小幅压入，切片 P95 比早期全量高，最近点和射线覆盖不一致，其他细节见复测记录。
- **外骨骼和桌旁联动**　新增 EX06 原始输入核验后重算与 EX07 独立故障副本。合成输入联调 [37/37](station4/tests.xml)，包含正常和失焦两局。运行轨迹与字段对照在 [联动演示](联调演示-station4.html)。未验证真实车辆、设备或真人。

- **正式切片落稳**　[f3b9909f 单测](slicePlank/tests.xml) 1/1 和 [混排](cutConfirm/tests.xml) 5/5。正式桌面砧板由手持物默认 35 g 调整为按体积和假定密度计算的 1.5552 kg。三片从松手到撤回 240 步最差 −0.07467 → +0.15688 mm。手对表面 51,642 次查询未见内侧点，刀柄与土豆松手后各 12 步无负间隙。持有期峰值 0.896 mm，手臂与手动物理步 P95 为 27.806 ms，GC0 两次。[末帧](cutConfirm/pinch/cut-ray-final.png) 有腕部接缝和叠片，支撑见 [日志](cutConfirm/unity.log)。

- **单手练习**　修复「桌面切片」练习误用正式圆刀柄的问题。[对照](practiceBase/tests.xml) 0/3 → [复验](practiceCheck/tests.xml) 2/3。练习恢复方形工具，持有 0 → 890 步，完成三次下压。正式双手旧输入仍失败，不能用练习结果替代。

- **构建与编辑器全量**　892934e6 的 [EditMode](editFinal4/tests.xml) 1,345 过、0 败、1 跳。保留 4 条引擎断言。[预检](preWin5/unity.log) 与 [win5](win5/smoke.log) 同源，34 场景启动错误 0，7 个 EX、两车型及经典、早餐和手部重开均检查到。倒奶预设完成 1,022 步，入杯 253 mL、洒出 0 mL。win4 的诊断场景曾被编辑器测试写入，归档后重建，推荐使用 win5。[切片](win5/smoke/CutPotato.png) · [拧盖](win5/smoke/UnscrewLid.png) · [倒奶](win5/smoke/PourResult.png)。PlayMode 全量需等 playFinal4 的完整结果，早期全量不能代表此包。
