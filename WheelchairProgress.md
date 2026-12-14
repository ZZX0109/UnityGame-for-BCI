# 虚拟轮椅开发记录

## 2026-12-14 第一轮

- UnityGame-for-BCI，codex/optimize-game03 @ d8524df9d28321a6a3e2d282fb80a47ab82481fb → codex/wheelchair-indoor-20261214。对照 29fae70 的上肢蒙皮及 glTFast 依赖，首轮沿用发布基线。
- Unity 2022.3.62f3c1，固定步长 0.02 s。锁定 Input System 1.8.2、XR Management 4.4.0、OpenXR 1.11.0、PICO OpenXR 3aa3e62bff41df618529eeb60ff02c29a515dafe。首次下载停滞后复用原工程同哈希 Library 包缓存。未修改包清单。
- 在 Assets/Neuralife/Wheelchair/WheelchairIndoor.unity 点 Play，运行时生成灰盒。原过街关卡保留为构建首场景。轮椅场景为第二项，现有过街包不会自动进入轮椅。
- 桌面驻车时在起点用 1、2、3、4 选门宽 1.10、0.90、0.80、0.60 m。松开方向键按 Enter 授权，W/S 前后，A/D 转向，左 Shift 慢行，Space 或 Esc 驻车。左右箭头转头，Home 回正，Tab 切俯视。沿走廊直行，过门后在 z 约 4.5 m 处右转。
- 头显预览使用宿主 Neuralife → PICO XR → Play in VR。左摇杆、A 确认、Y 慢行、X 或 B 停车、右摇杆按下回正。PicoRig 挂到无 CharacterController 的车轴，不执行行人 Move。待设备验证。
- 复测时在项目根目录创建 BuildOutput/Wheelchair，Unity 测试参数为 -batchmode -force-d3d11 -runTests -testFilter Neuralife.Wheelchair.Tests，分别以 -testPlatform EditMode 和 PlayMode 运行，指定 -testResults 和 -logFile。桌面相机图不含 IMGUI。

### 已验证与下一步

- BuildOutput/Wheelchair/numbers.xml，EditMode 5 项通过。四组轮速、死区与停驶重授权。批处理写出结果后在退出阶段滞留，已单独结束此测试进程。
- BuildOutput/Wheelchair/scene.xml，PlayMode 4 项通过。实际加载场景，0.90 m 门居中通过、偏右 0.15 m 受阻并退回，0.60 m 正倒均受阻，脚踏转弯中途被细腿拦截且能反转，模拟侧看后直行。检查 seat.png 和 top.png。第一人称默认看走廊，俯视可见车与桌。
- 目前为组件和场景几何测试，未覆盖完整键盘输入、真实头显或手柄。尚无完整 T01–T06 验收。下一轮接固定步输入回放、单次连续受阻事件和驾驶日志，用同一流程验证过门、转 90°、驻车与重新授权。检查设备心跳时效（现有 stamp 为 Unity 轮询时间）、失焦恢复、初始重叠及转弯余量。继续 D5 停车判定，再接 Game04。过街回归留到 D10。
