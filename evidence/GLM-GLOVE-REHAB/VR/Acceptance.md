# V01–V18 验收记录 · 2026-12-16

[运行与复现](README.md) · [硬件复核步骤](Device.md) · [接入清单](Integration.md)

表内每行的代码版本 S 均为 `3a53536fc45976c64e7ddd25911dc7c568664de3`。E 为 Unity 2022.3.62f3c1 batchmode。W 为 Windows 11 独立预览，输入为程序注入，未连接头显或手套。A 为 PICO Android ARM64 离线构建。H 为待测真机。W 的频率为合成观测步长。P 代表交付目录 Proof/20261216071004。仓库对应证据为 [results.txt](results.txt)、[review.jsonl](review.jsonl)、[构建摘要](build.txt)、[APK 检查](APK-check.txt) 和 [样例压缩包](contact-sample.zip)。各项可用 [Build.ps1](Build.ps1) 及 -gloveProof 复跑。画面来自 Unity 相机，采集后按顺序嵌入 Training.html。

|ID|环境及版本|操作和输入|通过条件与实际结果|证据|状态|
|---|---|---|---|---|---|
|V01|E S|新场景生成两次，重开旧入口|相机、事件系统、XR Origin、AudioListener 各一。两侧驱动及镜像标志正确，结构摘要相同。原追踪三个及手套三个场景均能打开，未发现缺脚本|build.txt，Verify.log|通过|
|V02|W S|双侧依次单指模拟|10 种输入仅改变对应的四路分组内通道，对侧不变，界面有模拟标记|results.txt V02，P/Finger-Demo-1.png|通过|
|V03|W S|固定腕姿，注入闭手手套格式及光学张开|选定来源独占。切回光学后无残留，测试数据属合成|results.txt V03|通过|
|V04|W S|五指固定，非原点 XR 父级下平移、旋转、转头|控制量不变，桌与球不动，左右相对已知数学变换的最大差均为 0.00000 mm、0.0000°。真实定位误差未知|results.txt V04|通过|
|V05|W S|头向射线注入，移开取消、开始、暂停、结束取消、恢复、重试|短停不触发，长停一次，保持注视不跨页重复触发，0 次误计。未实测头戴操作|results.txt V05|通过|
|V06|W S|72/90/120 Hz 同一握放轨迹，每步重复调渲染回调逻辑|三组均为 3 次，Approach、Hold、Release、Confirm 循环后 Complete。重复回调没有新增成绩|results.txt V06，P/FlexExport|通过|
|V07|W S|握合 0.4 秒后断开 4 秒，闭手恢复|仍为 Open、0 次。重新张开后才进入 Approach|results.txt V07|通过|
|V08|W S|空握、单指、跨球、预贴、过深、同侧|均为 0 次。分别记录 separated、opposition、opposition、Open、deep、opposition|results.txt V08|通过|
|V09|W S|实际骨骼和蒙皮，同一固定 72 mm 球|拇指对向支撑，达标分离才计一次。球未漂移，最大虚拟压陷 0.7555 mm，分离后恢复。中断 1 次，完成 3 次|P/grasp.png、side.png、released.png、Exports，Training.html|通过|
|V10|W S|历史回放暂停、倍速、从头再播|暂停时钟不动，2 倍速有效，均复算为 3 次及 1 次中断，目录无新增|results.txt V10，P/replay.png|通过|
|V11|W S|一次读取 8 个更高频样本，注入重复、乱序、缺号及溢出|提交 268，交付 8，拒绝 4，覆盖 256（11–266）。顺序及缺号故障可见，拒绝未来和超时腕姿。只覆盖软件队列|results.txt V11|通过|
|V12|W S|仅腕有效、无关侧失追、主侧失追、重定位和模拟挂起|仅腕连续消费 62 次，主侧失追立即停止累计。重新对齐和恢复后不吸附、不误计|results.txt V12，P/interruption.png、recovery.png|通过|
|V13|W S|单指、捏球、固定杯、双手四组及负例|依次完成 5、3、3、3 次。全手代单指、隔空捏、持续长握、双手中断均为 0。拇食屈伸另完成 3 次|results.txt V13，P/negative-*.png 及同名正例，review.jsonl|通过|
|V14|W S|模拟镜像与固定腕|蓝色示意位置，标注对侧未测量，副侧无观测序号。固定腕无几何计分|P/Ball-Mirror-0.png、fixed.png，results.txt V14|通过|
|V15|W S|两次导出和离线示例复算|同 ID 只导出一个目录，647 步，292 步 wrist 中断，完成 3 次。内置合成样例复算通过|results.txt V15，review.jsonl|通过|
|V15|H S|相同示例头显与 PC 对照|待按 Device.md 核对阶段、次数及原因，现场重复导出|devices.txt|外部阻塞|
|V16|A S|独立包构建与静态核验|独立包名，签名通过。ARM64、IL2CPP、OpenXR、PICO、手追踪权限和单场景齐备。VR 源码 237 个汉字静态缺失 0，七个共享文件恢复一致|APK-check.txt，build.txt，Android.log|通过|
|V16|H S|真机冷启动和画面|未验证启动、中文、双眼、材质及原安装包共存，按 Device.md 复跑|devices.txt|外部阻塞|
|V17|H S|坐姿左右手及连续运行 10 分钟|缺头显。实际型号、刷新率、帧时分位、掉帧、失追和重获待测。未用桌面帧率代替|performance.csv，Device.md|外部阻塞|
|V18|H S|裸手与戴手套对照，授权原厂同次记录逐通道比较|无头显、ZRH300 授权接口及同步原厂样本。腕部可用性和实际运动读取均未验证|Device.md，ZRH300.csv|外部阻塞|

原 Windows 三场景独立打包回归采用最终提交前的同一桌面模块。调用 GloveDelivery.Package 后运行 Neuralife.exe -gloveReview 指定目录 -contactReview，自带 12 项 CHECK 均为 True，最终回放 3 次。初次开发发现旧路由在 Awake 夺取控制、同帧截图复用蒙皮，两项均已修正并复跑。当前正式运行 26 组软件断言通过，另有 23 份封存目录完整性核对，含不同导出路径的同一会话及内置样例，不能作为 23 次独立训练。部分写入故障的独立目录正确标为 incomplete。
