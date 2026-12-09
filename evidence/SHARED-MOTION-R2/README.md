# Neuralife 上肢共享动态运行时 R2：Game04 验证

## 范围与实现

本轮只做肩部至手部上肢控制。躯干和身体坐标系仅作固定校准/碰撞参考，不开发躯干、下肢或全身运动控制。碰撞结果代表几何代理检测，不表示真实人体组织接触。

Game04 仍由原有 BilateralUpperLimbController 适配共享核心，并由既有 FullBodyPoseController 写骨骼。本轮没有替换 Game04 控制器、复制 Game03 控制器或增加第二个骨骼写入端。速度/加速度状态及左右臂成对动态步进现在由共享 UpperLimbRuntime 持有和计算；项目自身保留骨骼映射、碰撞代理和人体绑定。

Game04 原型将共享核心作为本地嵌入包加载，用于确认与 Game03 同一份源码可以编译和运行。该依赖调整只在隔离验证 worktree。

## 固定基线

- Game04 固定生产参考：a0fb6473cadd44de2255b57c502783893540dea2
- Game04 原型基线 HEAD：1369549cc5722f6937110519369be06ede48e3c8
- Game03 固定人体参考：50a69610f9e31c1f588e11db49360a1c883a38ef
- Game03 原型基线 HEAD：3066e1d52f2a983b8c293f1adbae4f990add3b85
- 修改前共享包来源：49143f0b8c3b893e768ac0fb9d17e22c34b61ce3
- Unity：2022.3.62f3c1

本轮没有提交、合并、推送或发布。

## 定向验证

- UpperLimbRuntimeBilateralMotionTests EditMode：2/2 通过。
- UpperLimbArmOnlyPrefabPlayModeTests.ArmOnlyRuntime_HoldsPoseOnLossAndResumesRealBoneReadback PlayMode：1/1 通过。
- 未复跑冻结的 R57、R58、B6、B7 测试。

## 运行数据

测试为 Unity 软件模拟，不是实际设备、患者或临床结果：

- 新鲜输入腕部移动：0.07028975 m
- 失追保持腕漂移：0 m
- 输入恢复后腕部移动：0.02161682 m
- 最大骨段长度残差：1.19e-7 m
- FK 腕残差：8e-8 m
- 对侧手臂漂移、身体锚点位移和锚点旋转漂移：均为 0
- 轨迹采样：start、fresh、stale_held、recovered 四阶段，记录左侧上肢几何回读和十通道关节角，同时核对对侧手臂漂移。

game04-arm-runtime-trace.json 是上述 PlayMode 用例本轮生成的四阶段数据；XML 与日志保留测试结果和控制台残差。

## 文件

- game04-shared-motion-editmode.xml / .log
- game04-arm-runtime-playmode.xml / .log
- game04-arm-runtime-trace.json
- SHA256SUMS.txt 与 PACKAGE-SHA256SUMS.txt
