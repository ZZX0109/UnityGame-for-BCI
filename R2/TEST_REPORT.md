# 验证记录
仅软件。下列分组有重叠，不合计为用例总数。文件相对本地 R2-evidence。

|结果文件|通过|失败|跳过|范围|
|---|---:|---:|---:|---|
|pBaseEdit.xml|49|0|0|追踪基线|
|dBaseEdit.xml|36|0|0|桌面基线，写完 XML 后退出卡住，已单独结束批处理|
|pBEdit.xml|50|2|0|初次移植，握杯反例保留|
|pCEdit.xml|52|0|0|修复后|
|pDEdit.xml、pEEdit.xml|3、2|1、1|0|拖动接触方向问题|
|pFEdit.xml|2|0|0|抬起与贴桌横向夹持|
|pGEdit.xml|69|0|1|含 EnterPlayMode 实际场景，缺指定外部录制|
|pHEdit.xml|24|0|0|新增挡笔负例，22 份非空模拟轨迹，另两项只测几何|
|bR2Edit.xml|37|0|0|桌面候选|

设置 NEURALIFE_R2_TEST_TRACES 为独立目录，运行 KitchenMotionTests。运行 python Tools/R2/inspect_sim.py 目录。五项正常输入均完成。22 份记录无恢复计分、双手托盘缺持有者或无指对持有告警。python -B -m unittest test_evaluation 在 Tools/R2 下通过 5 项。

图像 pG.desk.png、pG.task1.png 至 pG.task4.png 来自 TrainingWristPreview，手姿为测试样本。pG.milk.png 单独观察液流，不表示真实手部。TrainingG.apk 为 arm64 候选，签名 v2 核验通过，SHA256 7941D677726533D25D20617F6608E82F27FCB6AD17B7FFC235D04F8375881A65。H 只修改测试输入。

## 7ee8e9e8 增量回归
aPairEdit 20/20。aCompareEdit 旧版 2/5，pIEdit 新版 29/29，pJEdit 5/5。pKEdit 70/70，32 份非空 simK 轨迹审核通过。Tools/R2 下 python -B -m unittest discover 共 8 项通过。首次运行的缺录制跳过项仍待补测。

## 2a15b045 · 设备日志候选
pMeterEdit 70/70，包含同一文件内重定位编号递增。Tools/R2 单元测试 10/10，simMeter 下 32 份非空模拟数据无审计告警。与 A 同名的 20 条脚本都保留原判定，5 条成功，15 条无任务完成事件，后者包括滚动阻挡、失追、换指等局部测试，不能当成 15 次完整失败试次。额外反例另见 aCompareEdit。

|正常动作|物理步数|原始探针重叠峰值 mm|跨壁标志对象帧|
|---|---:|---:|---:|
|倒奶|380|4.12|0|
|切片|432|5.74|0|
|拧盖|1275|4.05|0|
|套笔帽|402|0.75|0|
|托盘|716|0.80|0|

上述量取新鲜有效探针到物体表面的负间距，剔除跨壁点。连续重叠统计为任一对象、任一手有负间距的连续物理步时长，不代表同一指穿模时长。手部蒙皮网格、物理挡板和光学原始探针必须分开验证。

simMeter-detailed.json 复算第 272 步开始流动、第 327 步回正。三次抬刀至有效下压为 123–185、222–279、316–373 步，均有两手支撑，左手离工具最近 40.09 mm，土豆最大位移不足 0.001 mm。拧盖 12 次换握，第 1214 步解锁，第 1261 步提起达标。笔帽深度峰值 34.61 mm，峰值时轴偏 0.48 mm。托盘左右各 14.28 s 有效支撑，最长稳定 6.46 s，杯在托盘坐标系最大偏移 0.49 mm。Tools/R2 加入旋转坐标系对照后 11/11。
d842c167 扩展到笔和托盘挡板。pBarrierEdit 73/74，直推手指触发 25 mm 弹簧漂移释放。pBlockEdit 3/4，掉落分离后挡口状态已解除。分别验证保持到碰阻和原始 72 mm 全程强推，后者要求挡住、超程释放、分离清空、全程不得分。pFinalEdit 75/75，pFinalPlay 3/3，simFinal-detailed.json 中套笔峰值 34.64 mm，轴偏 0.56 mm。其余四项主要数据与上版一致。桌面多轮结果和 18 个 Open3D 截面见 460b3db7 的 R2/DESKTOP.md。
## 右手意图与仿真适配
|日志 |通过 |失败 |跳过 |说明 |
|---|---:|---:|---:|---|
|dClipPlay|3|1|0|首窗超时|
|dClip2Play|6|0|1|20 个来源与任务组合，外部预测单列|
|dLegacyPlay|1|0|0|指定 S02 历史 ME 和 MI 文件后复测|
|dSharedPlay|2|0|0|抽出公共读取器后|
|hBaseEdit / hBasePlay|36 / 6|0|0|桌面手套|
|vBasePlay|1|1|0|VR 计时偏差|
|vClockPlay / vVisualPlay / vMatPlay|1 / 2 / 1|0|0|计时、模型开关、参考球位置|
|rBaseEdit / rBasePlay|46 / 3|0|0|RH5 限位、几何、回放|
|rTwinPlay / rFitPlay / rAnatomyPlay|6 / 1 / 1|0|0|前两轮图片未合格，第三轮重新取景|
|rSyncEdit / rSyncPlay|16 / 2|0|0|同步、故障、20 份输入与同场景预览|
附件 test_r2 19/19（仅虚拟总线与夹具），EEG 旧模拟 4、意图 5、频谱 3 通过。EEG/monitor.png 来源为本机 UDP。glove-r2.png 是固定腕屈伸，桌面模拟。elena-sync.png 是 RH5 预览里的虚拟手窗口。
MOVING test_r2_moving.py 4/4。EEG/MOVING/eval/aligned.png 为训练段第一轮，moving.json 保存时钟估计、输入 SHA256、误差与相关系数。

## 对侧手侵入 · 16:24
pGuardEdit 76/76，pGuardPlay 3/3，Tools/R2 Python 12/12，均无失败或跳过。simGuard-detailed.json 中 38 份非空轨迹的离线检查退出 0。稳定倒奶 242 mL、回正后完成。OppositeHandInterruptsFlow 在 140.8 mL 时引入对侧手指，一步暂停，体积不变、无完成，物权与重力仍在。只有碰撞代理，尚未在 PICO 检验手背和指根。
TrainingGuard.apk 为对侧手检查版 B 候选，com.neuralife.barehandfreedomlab.training、arm64-v8a、v2 签名验证通过，SHA256 09803C8E2EA1F600AECA51BE4EA5489730B5E53494BEF56B271EFA574944E556。与 A 同包名，未连接或安装。

## 回正复测
pReturnEdit 60/60、pReturnPlay 3/3，Python 13/13。simReturn-detailed.json 有 38 份非空模拟轨迹。正常 PourAndRightJug 第 327 步约 54.1° 停流不计分，第 337 步 44.13° 完成，入杯 242 mL，对侧手阻挡试次维持 140.8 mL。模拟结果不抵扣 200 行人工矩阵。

## 桌面 9525ff20
dGuard4Edit 43/43，dGuard5Play 2/2，test_hoi_recorder 6/6。低位反例在 dGuardPlay 中通过，其他两项早期失败。详见桌面 R2/DESKTOP.md 与本地 pour-final.json、desk-pour/mesh。正式 264 mL、洒出 0，第 2186 步完成一次。新正式与练习轨迹均无对侧穿入，低位反例阻挡 348 步，入杯 0。真实手控未跑。

## 16:39 定时复核
dLip2Edit 45/45、dLip2Play 5/5，0 跳过。正式搬移段仍与对侧壶交叉 77 步。添加逐步断言，dLip3Play 0/2，25 mm 拱高触及腕偏转限位。保持原限位，测试改为从侧面接近再平移，dLip4Play 2/2。九份日志的编译错误和常见异常模式均未命中。五项倒奶用例按最终有效结果为 5 过、0 败、0 未跑，重跑不累加。正式 250.8 mL、洒出 0，遮挡 32 步未记量。
测试与失败归档见 r2/desktop-tasks 的 R2/DESKTOP.md。Python 7/7。未将累计重跑算成额外覆盖。

## 18:35 分批复核
桌面最终有效专项 9/9，切三片、托盘、套笔 26.19 mm、开盖 3.00068 圈后上提 48.8 mm、正常倒奶 250.8 mL。中间失败保留在 dCarryPlay、dCarry4–6Play。几何及规则 dCarry5Edit 47/47，瓶身约束修订后 dCarry7Edit 44/44、dCarry7Play 1/1。追踪 pFlowEdit 63/63、pFlowPlay 3/3、pStreamEdit 1/1。Python 桌面 8、追踪 14、MOVING 8 项通过。软件重跑不累计，未发起人工佩戴。

## 20:40 合成回归
桌面 dWall11Edit 47/47。dWall10Play 3/3、dWall11Play 2/3、dWall12Play 3/3。区分流束与壶底遮挡后按最新路径倒奶共 7/7，历史失败详见进度文件。追踪 pClock3Edit 83/83、Play 3/3，49 条非空模拟轨迹无审计违规。上述日志未检出所查编译错误和常见运行异常，不含断言，也不保证无警告。Python 桌面 9/9、追踪 20/20、EEG 13/13。人工 200 行均未运行。

## 2026-12-18 22:39
最终分批去重，桌面 EditMode 59/59、PlayMode 23/23，追踪 87/87 和 3/3，Python 桌面 13/13、追踪 21/21、EEG 14/14、离线反馈 7/7。中间失败和修复过程保存在 Reports/Progress/2026-12-18_22-39.md。人工 A/B 0/200 已执行。

## 2026-12-19 00:35
dFree0Play 0/1、dFree1Edit 35/35、dFree1Play 1/2、dFree2Play 1/1、dFree3Play 3/3。最终 4 项 PlayMode 定向复测均通过。pAltEdit 6/6。Python 桌面 14/14、追踪 23/23、脑电 16/16、反馈 9/9。53 条既有合成训练轨迹和新增 6 条无审计违规。人工矩阵 200 未运行。旧版失败、逐步距离和图像索引见 Reports/Progress/2026-12-19_00-35.md。

## 2026-12-19 02:44
dAir11Edit 35/35。dAir10Play 8/10，球双向及腕部已通过，另两项失败。dAir11Play 2/5，修正滚动和接收间隙后 dAir12Play 5/5。dAir13Play 1/7，截图目录问题修正后 dAir14Play 6/6。pQuietEdit 12/12。Python 桌面 15/15、追踪 23/23、脑电 8/8 与 16/16、只读反馈 11/11。PICO 真机与人工矩阵 200 行未测。CPU 分项和失败详情见 Reports/Progress/2026-12-19_02-44.md。

## 2026-12-19 04:48
桌面 dSweep6Edit 4/4、dSweep6Play 8/8、dSweepADLPlay 7/7，工具 16/16。球双向及两项边界取 dSweep4Play 的四条通过轨迹，当次其余三个长方体用例中提前放手失败，已在 dSweep6 重测。五项正式软件路径的倒奶 290.4 mL、切片 3、旋开 3 圈后抬起 48.9 mm、套笔 26.1 mm、端盘双支撑 291 步，零重复得分。追踪 pPen1Edit 104/104、pPen1Play 3/3，Tools/R2 24/24。70 份模拟试次无审计违规和无支撑计分，另 5 个纯几何文件未形成试次。五项模拟正例 242 mL 零洒出、3 刀、3.001 圈、35.08 mm、端盘无掉落。EEG 10+16、反馈 13 项通过。详见 Reports/Progress/2026-12-19_04-48.md，包括失败样本、手测和构建边界。

## 2026-12-19 06:48
追踪 pSkin4Edit 1/1、pSkinFinalEdit 106/106、Play 3/3，桌面 dGuard1Edit 4/4、Play 3/3、五项和长方体握姿 7/7。Python 追踪 25/25、桌面 17/17、脑电 27/27、反馈 14/14。人工矩阵 200 项未运行。失败过程和测试资产见 Reports/Progress/2026-12-19_06-48.md。

## 2026-12-19 08:46
dAnchor53APlay 0/1 暴露回稳后食指仍穿入。修复后 dAnchor53BEdit 4/4、BPlay 4/4、CPlay 11/11、ADLPlay 5/5。Python 桌面 18/18、合成 13/13、意图及 MOVING 17/17、反馈 17/17。归档复算追踪训练 72 条与前次一致。人工 200 条仍未运行。

## 2026-12-21 09:12
交付代码对应桌面 dDelta55APlay 2/2、Python 交接 20/20、合成脑电 14/14、意图及移动 17/17、反馈 18/18。已撤回的候选 B Edit 4/4、Play 1/2，C Play 6/7。见 Reports/Progress/2026-12-21_09-12.md。
