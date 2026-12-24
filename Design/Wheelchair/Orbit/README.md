# Neuralife Orbit · 室内虚拟轮椅

![Unity 新旧对照](Evidence/Compare.jpg)

[原车](Evidence/baseline.png) · [新车近景](Evidence/orbit.png) · [背面](Evidence/rear.png) · [远景](Evidence/far.png) · [驾驶](Evidence/driving.png) · [握杆](Evidence/grip.png) · [场景](Evidence/vehicle.png) · [测试明细](Evidence/Tests.csv)

## 版本与使用

2026-12-24 核对 GitHub：`codex/wheelchair-indoor-20261214` 为 731588e9，`integration/neuralife-wheelchair` 为 cc52962d，`r3/b-wheelchair-1710` 为 18e6d51f。本机 QA 的 `Sources/Wheelchair`（repair/rc-wheelchair）、V2/Chair 运行包 globalgamemanagers 内的版本号均为 `18e6d51f0f81e0213379c571380bbc20fdeb1ecf`。本次基于此版本建立 `feature/chair-industrial-20261224`。构建代码 `e8c5d7dff2df42860c2ee818a60c40ec4ab6945b`。场景 `Assets/Neuralife/Wheelchair/WheelchairIndoor.unity`，GUID 7a6a7688b61a4c5fa283ef25155696fb，避免进入默认过街场景。开发入口见原 `WheelchairProgress.md`。

桌面松开摇杆后按 V 循环第一人称、后侧跟随、机械调试；方向键环视，Home 回正，Tab 保留俯视。青色是实际扫掠盒，橙色为轴线。鼠标驾驶仅在第一人称使用，瞄准杆帽、按下拖动、松开驻车。观察时可按 M 切键盘，归中 Enter 授权，WASD、Shift、Space 沿用原操作。停稳 DOCKED 后 C 进入桌面，N 开始连续三杯，先确认杯，再确认垫。桌面操作回到原视点。PICO 保持原追踪视角，不在头显中强制换跟随相机。

## 机械和人体接口

Unity 米制，车轴中点地面为原点，X 向右、Y 向上、Z 向前。Blender 采用 X 右、Y 前、Z 上。`WheelchairIndoor.Seating` 提供 `OrbitRig` 引用，挂点读世界位姿，数组按左、右，脚轮按 FL、FR、RL、RR。替换外观需保持标定或重新生成、检查尺寸，当前资产适配默认 Profile。

|部位|Unity 本地坐标或说明|
|---|---|
|座面、骨盆参考、眼点|(0,.490,0)、(0,.586,.036)、(0,1.168,0)；pelvis 仅为初配参考|
|手腕 / 足底|(±.270,.760,.170) / (±.110,.122,.545)，足底随铰链变化|
|控制器|controller 原点 (.270,.716,.261)，Grip 高 .799，Top 高 .819；保留 7 mm 平移输入，Stem 独立绕底部倾斜，掌部仍由 SeatedDriver 写入|
|驱动轮|中心 (±.270,.160,0)，绕 X，差速轮距 .540、半径 .160|
|脚轮|前 (±.240,.171,.390)、后 (±.192,.171,−.276) 主销绕 Y，滚轮半径 .069 绕转向后的横轴；依据碰撞裁剪后的轮行程计算，未模拟真实悬挂载荷|
|脚踏|Hinge_L/R (±.110,.107,.430)，绕 X；TiltPlate(0/1,0…12°) 为外观与适配接口，默认水平。RoboticArmMount 预留左侧安装位|

原 RehabChair 前脚轮中心在 ±.192、Z=.302，而运行碰撞中心为 ±.240、Z=.390。已按实际盒中心定位。Unity 两级 LOD 静置外廓均为宽 .680、长 1.010、高 1.148 m，前后端 .665/−.345 m。Profile.length=1.10 是原标称长度；脚踏、车尾的原扫掠极值 .666/−.350，不能直接把标称长度当网格长度。碰撞使用原 13 个简化盒，非逐三角接触，脚轮回转侧缘、脚踏抬高后与盒存在差异。保留 `ChairCollisionGuard` 的扫掠及旧回放逻辑，公开只读盒列表用于调试。差速、停靠、桌面物理抓取、杯垫判定、记录和回放算法沿用原文件。已校验 Elena 手部，Atlas/Iris 全身坐姿、肘膝间隙、不同体型的个人标定仍需跨分支联调。

## 重建与移动端预算

Blender 5.2.3：在项目根执行 `blender -b --factory-startup --python-exit-code 1 -P Design/Wheelchair/Orbit/build.py`，生成 `Orbit.blend` 和 `Assets/Neuralife/Wheelchair/Orbit/Orbit.fbx`。Blender 中 Far_ 默认隐藏。Unity 2022.3.62f3c1 菜单 Neuralife → Wheelchair → Bind Orbit 写入 `Assets/Neuralife/Wheelchair/Resources/Orbit.prefab`。运行时使用 prefab，原 `Resources/RehabChair.fbx` 保留作对照。构建使用 `Neuralife.Wheelchair.Editor.IndoorBuild.Windows` 或 Android 方法。

Unity 车体 LOD0 24,864、LOD1 6,696 三角面，较旧 FBX 30,072 分别下降约 17.3% 和 77.7%。两级各 16 个 Renderer，共用一份顶点色材质，无新增车体贴图；手部贴图另计。LOD 屏占高度阈值 .29/.001；共用握把和杆帽，保留机械轴，关闭车体阴影、光探针和反射探针，着色器支持立体实例化。网格导入合并材质时要求 Read/Write。原车仍在 Resources，包体含对照资源。面数是资产统计，非 GPU 帧时间或实际 draw call 数。

## 许可和参考清单

本轮车体由参数脚本生成，采用超椭圆截面、分段腰背支撑、双层外壳、七辐轮毂、独立脚轮和双侧脚踏。无下列第三方轮椅网格、贴图、绑定、商标或厂商图像随包分发。新建资产按项目权属管理，未另授 CC 许可。

- [Tijerín Art Studio · Sketchfab](https://sketchfab.com/3d-models/compact-electric-wheelchair-rigg-100-free-1a0023c0c80e4fee9e8a75d2ce04d50d) 页面 CC BY 4.0；[同名 Fab 条目](https://www.fab.com/listings/4d20e4e4-b6ff-4060-93a4-06a87ab58335) 页面数据 CC-BY。仅参考紧凑座舱和独立摇杆。
- [Ar3Designer · VoltRide](https://sketchfab.com/3d-models/voltride-mobility-chair-cf8e1888234843d5968cd427112861b9) 页面 CC BY 4.0，未绑定，参考轮毂和外壳层次。[tevy 手动轮椅](https://tevy.dev/models/wheelchair) 页面 CC0，参考石墨色骨架与软垫。
- [WHILL Model C2](https://whill.inc/us/whill-model-c2/) 与 [Permobil M3 Corpus](https://www.permobil.com/en-us/products/power-wheelchairs/permobil-m3-corpus) 为工业设计参考，分别关注紧凑包覆和中驱布局、座椅支撑；未取得产品资料再分发许可。
- 原车 `RehabChair.fbx` 代码库记录 8173a6ee，ZZX0109，参见 `Design/Wheelchair/layout.py`、`drive_fit.py`、`SeatedStudy.blend`。原车 SHA256 064e9cde6782d823943327bcb9fb62fb3b65e912e28588b6b9ac50cc3d8d4de1。项目已有资产未另行授权。
- 现有 ElenaDriveHands.fbx 与 ElenaHand_BaseColor.png：Elena FF，[Rigged Hand](https://sketchfab.com/3d-models/rigged-hand-eae97cc2a742413cb5338ab942b12c1e)，[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)。原适配包含镜像、手型采样及腕姿对齐。沿用其授权与 [原署名](Elena.md)。

## 功能验证

旧版单独工作树 48/48；新分支 EditMode 6/6，PlayMode 50/50（原 48 项及两项新测试），Python unittest 29/29。覆盖门宽通行、窄门拦截和倒退、转向扫掠、停车授权与失焦、握杆、取杯、错垫重抓、连续三杯、日志和回放。最初 `Top` 命名不兼容，修正后仍出现第三垫候选丢失；恢复局部原点并居中接触网格 bounds 后原断言通过。新增测试覆盖两个 LOD 尺寸、材质、脚轮中心、轮转、铰链、杆身和三种桌面视角位置。使用 Unity 批处理 `-runTests -testFilter Neuralife.Wheelchair.Tests -testPlatform PlayMode`，EditMode 同理；`python -B -m unittest discover -s Design/Wheelchair`。桌面手感、PICO 真机安装、双眼画面、帧时间、控制器、眼动和长时性能均未人工验收。

Windows 历史合成试次 `Evidence/Wheelchair/Continuous/Trial` 播放器复算：[运行计数](Evidence/Replay.json)。结果 {'complete': True, 'counts': {'cup-physics.ndjson': 2079, 'drive.csv': 2915, 'events.csv': 78, 'table.ndjson': 2107}}。

离线回放统计 batch_completed=1、batch_cycles=0。回放未计入重新握杆的人工驾驶循环。同一版 PlayMode 的 MultiBatch 合成鼠标试次：batch_completed=1，batch_cycles=1。以上均为软件验证。

PICO：ARM64 APK 已核对版本、签名和 ZIP 完整性。未安装，未真机验证。沿用 `com.neuralife.wheelchair.vr`。SHA-256 `aa230ad82ec44aee13cac03aad3f17fbc2ed757d1f85e761ed22f2ad818d2bdc`。
