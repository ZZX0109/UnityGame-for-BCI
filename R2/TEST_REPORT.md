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
