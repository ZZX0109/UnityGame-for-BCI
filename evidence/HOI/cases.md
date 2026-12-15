# 24 组验收分项

通过 41 · 未运行 18 · 失败 4 · 跳过 1

- 部分已测，仍有未运行或跳过　T01、T03、T05、T06、T08、T09、T11、T12、T13、T16、T18、T20、T22、T23、T24
- 全部行已通过　T02、T04、T07、T10、T21
- 有失败　T14、T15、T17、T19

行数按平台和证据等级展开，不等同于通过的整组数。跨工程链接要求保留并排的四个检出目录。基线、SHA、来源与预期见 [CSV](cases.csv)。

|编号|场景|工程|层级|状态|观察|证据|
|---|---|---|---|---|---|---|
|T01|空握、按住再靠近、松开重试|Desktop|PlayMode|通过|悬空握持输入无绑定，先握后靠近可得一次绑定，退出再开无旧分数|[查看](tests/record-b.xml)|
|T01|空握、按住再靠近、松开重试|Tracking|PICO 实操|未运行|没有现场头显观测|[查看](../../../Tracking/evidence/HOI/apk.json)|
|T02|直立杯半径 37.5 mm，中段目标点偏移 (51,51) mm，实际指腹均在外|Desktop|EditMode|通过|目标点偏离 34.625 mm，拒绝矩形角假阳性。没有从目标点推断指腹|[查看](tests/p0-edit.xml)|
|T03|食指轻触、同侧两指、两指碰不同杯子、过深穿透|Desktop|PlayMode|通过|单指输入不持有，合拢到对向双指才建立约束|[查看](tests/pinch-b.xml)|
|T03|食指轻触、同侧两指、两指碰不同杯子、过深穿透|Desktop|PlayMode|未运行|同侧双指、不同两杯和深穿透的全部独立场景负例未跑齐|[查看](tests/neg-a.xml)|
|T04|进场、切任务、复位、退出再进入|Desktop|PlayMode|通过|初始与复位稳定后杯底差 0.000 mm，未检出 406 或幽灵约束|[查看](tests/p0-play.xml)|
|T04|进场、切任务、复位、退出再进入|Desktop|EditMode|通过|激活停用的训练物体后校验碰撞体与桌面、回放物体及其他训练物体无交叠|[查看](tests/edit-e.xml)|
|T05|同一杯子在自由桌面及 ADL 对捏、提起、转腕、释放|Desktop|PlayMode|通过|先轻触、物理持有、抬起、转腕和张开。自由和 ADL 各一次绑定及释放|[查看](tests/record-b.xml)|
|T05|同一杯子在自由桌面及 ADL 对捏、提起、转腕、释放|Desktop|桌面实操|未运行|有可操作入口，缺人工自由操作记录|[查看](README.md)|
|T05|同一杯子在自由桌面及 ADL 对捏、提起、转腕、释放|Desktop|回放|通过|重新输入原有手部控制，110 帧画面含持有、抬升、释放|[查看](replay-041754-free-032319/desktop.mp4)|
|T06|两手争抢、交接、接手方中途撤回|Desktop|EditMode|通过|原协调器的所有权、交接和争抢规则|[查看](tests/edit-e.xml)|
|T06|两手争抢、交接、接手方中途撤回|Desktop|PlayMode|通过|原桌面交接一次转移，非真人输入|[查看](tests/neg-a.xml)|
|T06|两手争抢、交接、接手方中途撤回|Desktop|PlayMode|未运行|601 上的接手方撤回没单独跑|[查看](README.md)|
|T06|两手争抢、交接、接手方中途撤回|Desktop|PlayMode|通过|隔离物理场景回归包含两件物体、交接、撤销和驱动测试，7 条均通过|[查看](tests/confirm-play.xml)|
|T07|壶口低于杯口、壶口偏离、转腕正常倒入|Desktop|EditMode|通过|低位、偏移及低倾角拒绝，命中、暂停、恢复和到量|[查看](tests/p0-edit.xml)|
|T07|壶口低于杯口、壶口偏离、转腕正常倒入|Desktop|PlayMode|通过|54.25° 零流量。修正手部输入后双手移杯提壶、移出、暂停、重新对准并达 0.202 L，第八次洒出 0.198 L，第九次 0.1848 L 且持稳 48 步|[查看](tests/pour-i.xml)|
|T07|壶口低于杯口、壶口偏离、转腕正常倒入|Desktop|离线复核|通过|逐物体、逐手核对 6 个关键帧。保留穿透、不确定和网格边相交次数|[查看](pour-040932/reference.csv)|
|T07|壶口低于杯口、壶口偏离、转腕正常倒入|Desktop|回放|通过|首版控制回放停在 0.154 L。增加重新对准后的持稳输入，521 帧复跑达 0.2024 L，暂停和松开可查|[查看](replay-041805-pour-041549/timeline.csv)|
|T08|整罐同转、转够未抬离、解锁后再抬离|Desktop|EditMode|通过|整组转动零进度，满三圈未抬离不完成，再抬离完成|[查看](tests/p0-edit.xml)|
|T08|整罐同转、转够未抬离、解锁后再抬离|Desktop|PlayMode|未运行|空握拒绝已测，未录到完整开盖|[查看](negatives/UnscrewLid)|
|T09|笔帽相隔 40 mm 对准不动 2 秒、侧向插偏、正确插入|Desktop|EditMode|通过|悬空 40 mm、偏 2 mm 均不插入，穿过入口至 24 mm 可完成|[查看](tests/p0-edit.xml)|
|T09|笔帽相隔 40 mm 对准不动 2 秒、侧向插偏、正确插入|Desktop|PlayMode|未运行|空握拒绝已测，未录到完整插入|[查看](negatives/CapPen)|
|T10|托盘初始杯距目标 80 mm、原目标半径 90 mm，第二手远离|Desktop|EditMode|通过|起点距目标 180 mm，半径 90 mm。远端第二手拒绝，静止不送达|[查看](tests/p0-edit.xml)|
|T10|托盘初始杯距目标 80 mm、原目标半径 90 mm，第二手远离|Desktop|PlayMode|通过|连续空握和复位无绑定无交付|[查看](negatives/CarryTray)|
|T11|双手端起、改变高度差、移位、单手松开、再端稳|Desktop|EditMode|通过|受支撑并稳定送达，悬空和单侧不完成|[查看](tests/p0-edit.xml)|
|T11|双手端起、改变高度差、移位、单手松开、再端稳|Desktop|PlayMode|未运行|完整双侧抬运、高差与重新握稳未完成|[查看](negatives/CarryTray)|
|T12|切片任务静止重叠、复位、完整受控动作|Desktop|EditMode|通过|重叠不计数，三次完整虚拟动作各计一次|[查看](tests/p0-edit.xml)|
|T12|切片任务静止重叠、复位、完整受控动作|Desktop|PlayMode|未运行|生成与复位已测，完整受控正例未录到|[查看](negatives/CutPotato)|
|T13|训练开始未绑定、按实体键与测试入口执行等效命令|Desktop|PlayMode|通过|训练初始 Ready，通道和命令触发动作，空握无分，释放结束|[查看](tests/operator-a.xml)|
|T13|训练开始未绑定、按实体键与测试入口执行等效命令|Desktop|实体键|未运行|未通过真实键盘录制人手操作|[查看](README.md)|
|T14|笔刻线实测、整手平移、沿笔轴换握|Desktop|PlayMode|通过|实测两条刻线相隔 60 mm，半径 4 mm，长度 160 mm，空中输入不计换握|[查看](tests/operator-a.xml)|
|T14|笔刻线实测、整手平移、沿笔轴换握|Desktop|PlayMode|未运行|完整相对换握与稳定控制未取得正例|[查看](README.md)|
|T14|笔刻线实测、整手平移、沿笔轴换握|Desktop|Stage2 PlayMode|失败|旧场景平移、交替接触及换握三条基线失败仍在，独立于新笔训练|[查看](tests/final-play.xml)|
|T15|从不同初始手腕姿态翻骰子，整腕转、停在棱边|Desktop|PlayMode|通过|21 个表面点、整腕同转相对角为零、棱边未定和顶面计算|[查看](tests/operator-a.xml)|
|T15|从不同初始手腕姿态翻骰子，整腕转、停在棱边|Desktop|PlayMode|未运行|不同初始掌姿下主动掌内翻面未录到|[查看](README.md)|
|T15|从不同初始手腕姿态翻骰子，整腕转、停在棱边|Desktop|Stage2 PlayMode|失败|旧场景圆柱和球盒旋转两条基线失败仍在，不能当作新骰子成功|[查看](tests/final-play.xml)|
|T16|FinePinch 回放、手动自由捏取、主动松开、被动掉落|Desktop|回放|通过|原 FinePinch 物理抓取移动释放|[查看](tests/operator-a.xml)|
|T16|FinePinch 回放、手动自由捏取、主动松开、被动掉落|Desktop|PlayMode|通过|404 单指负例，双指提起，握持意图仍在时失去支撑|[查看](tests/pinch-b.xml)|
|T16|FinePinch 回放、手动自由捏取、主动松开、被动掉落|Desktop|PlayMode|未运行|反侧输入与同一试次重抓的完整组合未运行|[查看](README.md)|
|T17|QWERTY、九键、琴键轻触、按下、持续、抬起|Desktop|PlayMode|通过|R24 QWERTY 和九键指腹保护、钢琴单音与再按|[查看](tests/keys-play.xml)|
|T17|QWERTY、九键、琴键轻触、按下、持续、抬起|Desktop|旧键盘 PlayMode|失败|旧 CODEXH12005 六条失败也在改前出现，包括 Shift 及按指尖位置自动对准键帽的旧轨迹|[查看](tests/final-play.xml)|
|T18|琴键偏移 3 mm、骨端下探 6 mm，另测边缘、快敲、和弦|Desktop|EditMode|通过|物体局部顶面，24 键四种偏移和三种行程步幅，侧向进入不触发|[查看](tests/keys-edit.xml)|
|T18|琴键偏移 3 mm、骨端下探 6 mm，另测边缘、快敲、和弦|Desktop|PlayMode|通过|双手和弦、快速再按、抬手、失追停止发声|[查看](tests/keys-play.xml)|
|T18|琴键偏移 3 mm、骨端下探 6 mm，另测边缘、快敲、和弦|Desktop|PlayMode|通过|两拇指分占 C4 顶面，两个合法按下共用一个音源，第一指抬起保持，最后一指松开停止|[查看](tests/confirm-play.xml)|
|T18|琴键偏移 3 mm、骨端下探 6 mm，另测边缘、快敲、和弦|Desktop|PlayMode|未运行|实际键罩侧擦和前后遮挡全组合未测|[查看](README.md)|
|T19|裸手空捏、左右交叉、遮挡、失追恢复、同帧多次更新|Tracking|EditMode|通过|合成 26 关节、捏合、过期、重复、短时缺帧和恢复|[查看](../../../Tracking/evidence/HOI/tests/xr-b.xml)|
|T19|裸手空捏、左右交叉、遮挡、失追恢复、同帧多次更新|Tracking|设备回放|跳过|未提供 NEURALIFE_CONTACT_REPLAY|[查看](../../../Tracking/evidence/HOI/tests/xr-b.xml)|
|T19|裸手空捏、左右交叉、遮挡、失追恢复、同帧多次更新|Tracking|PICO 实操|未运行|只完成包体检查，没有现场空捏、交叉和遮挡结果|[查看](../../../Tracking/evidence/HOI/apk.json)|
|T19|裸手空捏、左右交叉、遮挡、失追恢复、同帧多次更新|Desktop|来源回归|失败|旧 R12 期望 Controller 却读到 Tracked，改前同样失败，不作为 PICO 数据|[查看](tests/final-play.xml)|
|T20|注视后轻触、真实绑定、辅助跟随、眼动缺帧|Desktop|EditMode|通过|时钟不明记为缺失，辅助持有与物理计数分开|[查看](tests/eye-edit.xml)|
|T20|注视后轻触、真实绑定、辅助跟随、眼动缺帧|Desktop|PlayMode|通过|头部方向代理和回放，不假定时钟一致。首版旧断言失败，修正后通过|[查看](tests/eye-b.xml)|
|T20|注视后轻触、真实绑定、辅助跟随、眼动缺帧|Tracking|真机眼动|未运行|缺少实测眼动和同步信息|[查看](../../../Tracking/evidence/HOI/apk.json)|
|T21|灵巧手指腹球半径 6 mm，球心同时超出圆柱端面和外侧各 5 mm|Bench|EditMode|通过|6 mm 球的双 5 mm 圆柱棱边间隙约 +1.071 mm，另测盒角、轴和端面|[查看](../../../Bench/evidence/HOI/tests/bench-edit.xml)|
|T22|八区探头、单侧支撑、双侧、断联和压力回放|Bench|EditMode|通过|八区模拟探头、单侧双侧、掉包、缺区及回放|[查看](../../../Bench/evidence/HOI/tests/bench-edit.xml)|
|T22|八区探头、单侧支撑、双侧、断联和压力回放|Bench|PlayMode|通过|独立台架回归，重跑正常退出|[查看](../../../Bench/evidence/HOI/tests/bench-confirm.xml)|
|T22|八区探头、单侧支撑、双侧、断联和压力回放|Bench|真实传感器|未运行|无真实压力或力测量|[查看](../../../Bench/evidence/HOI/tests/bench-edit.xml)|
|T23|鼠标握杆、拖动、释放、控制器输入|Driving|PlayMode|通过|指针未命中拒绝、点击、拖动、释放、停止与手部跟随，单列辅助输入|[查看](../../../Driving/Evidence/HOI/tests/drive-play.xml)|
|T23|鼠标握杆、拖动、释放、控制器输入|Driving|EditMode|通过|原驾驶与停止逻辑|[查看](../../../Driving/Evidence/HOI/tests/drive-edit.xml)|
|T23|鼠标握杆、拖动、释放、控制器输入|Driving|PICO 实操|未运行|控制器路径保留，未连接实机|[查看](../../../Driving/Evidence/HOI/tests/drive-play.xml)|
|T24|同一轨迹做改前改后、三视角与离线网格复核|Desktop|PlayMode|通过|保存三视角、逐步事件，重放一次持有提起释放|[查看](tests/record-b.xml)|
|T24|同一轨迹做改前改后、三视角与离线网格复核|Desktop|Open3D|通过|比较两次六时点的顶点和三角形，保留不确定及相交|[查看](metrics.csv)|
|T24|同一轨迹做改前改后、三视角与离线网格复核|Desktop|同轨迹改前改后|未运行|改前无同一 ADL 控制入口，不能宣称完成配对实测|[查看](before-after.md)|
|T24|同一轨迹做改前改后、三视角与离线网格复核|Desktop|PlayMode|通过|回放重复步、来源切换、替换目标、原点变化、越界手指值分别拒绝，撤销意图。合法录制仍可重放|[查看](tests/pour-g.xml)|
|T24|同一轨迹做改前改后、三视角与离线网格复核|Desktop|回放|通过|两个连续 MP4 均由双臂控制量再次驱动物理模拟录制，带独立帧表。旧版倒奶回放失败样本仍保留|[查看](tests/movie-b.xml)|
