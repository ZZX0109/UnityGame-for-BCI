# Neuralife 眼动追踪与交互

本目录提供运行、复验和移植说明。眼动实验室独立运行，物体交互另外接入既有 PhysicalGraspLab。两者共用采集、滤波、锁定和日志代码。安装包不上传实验文件。

## 快速使用

1. 在 Windows 中保留整个 Windows 文件夹，启动 `NeuralifeEyeTrackingLab.exe`。默认用鼠标模拟视线。鼠标点击操作菜单，空格切换记录，R 将面板放到正前方。面板左侧切换任务和数据源，顶部切换滤波，右侧设置参数。
2. 在 PICO 中打开 **Neuralife Eye Lab**。戴好头显允许眼动权限，确认系统眼动开关打开。用黄色头向指针对准菜单并按扳机，或先张开再捏合。若未授权，选择“申请设备权限”，也可在系统应用权限页操作。使用“系统眼动校准”，完成校准后返回。若系统没有对应跳转入口，请从系统设置进入眼动校准。白圈表示交互视线，黄点只操作菜单。
3. 选择“真实眼动”，确认 OpenXR 开启、追踪有效。九点任务每点默认 2 秒，前 350 ms 留给眼睛转移。尽量保持头部静止，只用眼睛跟随亮点。结束后记录九区域的角误差、头部转角及眼相对头部的转角。分别测试 1.2、1.8、2.4 米虚拟面板。面板按比例缩放以保持角尺寸，桌面另有视窗适配，以 CSV 的 board_m 为准。
4. 平滑追踪可选水平、垂直、圆周、八字和变速路径。视觉搜索按提示寻找特定颜色和形状。注视选择依次确认高亮数字，可选停留、捏合、外部 BCI。Windows 鼠标在捏合模式下以单击模拟并标为 SimulatedClick。BCI 模式只有接入外部事件才会确认。
5. Windows 顶栏点“手眼抓握”进入原抓握实验场。F8 开始或保存眼手记录，F9 停止并切换数据源。先看目标，再用原本的操作方式抓握。右下角可返回实验室。回放标记 REPLAY，双手日常活动的运动学持有单独标记 ADL_KINEMATIC。当前 PICO 独立 APK 仅含眼动实验室，未打包桌面抓握界面。

### 真机验收

- 在真实眼动通道做九点，查看每点有效样本、头部四元数变化、眼相对头部角度变化、目标切换和角误差。比较相同视区的头向通道，避免把头向当眼动。出现有效数据才具备继续评估的条件。头显声明支持扩展、应用启动或视线光标可见均不能单独证明眼动精度。
- 主动遮挡或临时摘下头显后，检查 invalid、Lost/Recovered 或暂停结束记录。追踪无效期间不能触发新的选择。重新佩戴后重复九点，检查校准漂移。退出系统授权页后确认再次获得应用焦点。
- 单独验证 XR Hands 的左右拇指、食指跟踪。先分开到 34 mm 以上，再捏至 20 mm 以内，失追后先重新张开。如果系统未提供有效双指关节，不能由扳机代替捏合通过验收。
- 保留真实 CSV 在本机，按任务单独归档。没有该记录时，真机眼动、校准效果、独立眼动与真实捏合均保持待验证。

## 分析实验数据

- Windows 默认数据目录为 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Neuralife Eye Lab\EyeLab`。Unity 编辑器采用工程产品名 Game04-VirtualHand。设备目录为 `/sdcard/Android/data/com.neuralife.eyetrackinglab/files/EyeLab`。
- 在本目录运行下面命令。第一条自动分析 Windows 最新记录，第二条处理指定文件，第三条从已连接的 PICO 复制并分析最新实验室记录。采集脚本只读设备，输出默认在“文档”下的 NeuralifeEyeLab。也可用 -Adb、-FileName 和 -Output 指定路径。需要 Python 3.9 以上，分析程序只用标准库。

```powershell
python -I .\analyze_gaze.py
python -I .\analyze_gaze.py .\example.csv -o .\Analysis
.\collect_pico.ps1
```

打开输出中的 `report.html` 查看有效率、任务统计、分区结果和热图的 XY、XZ、YZ 投影。悬停可读出世界坐标与停留时间。程序同时保存 `summary.json`，按文件、任务段和来源分组。多次执行到同一输出目录会更新分析结果，输入 CSV 不被改写。

## 处理规则

| 环节 | 实现与解释 |
| --- | --- |
| 数据源 | GazeSensor 从 OpenXR 的 EyeGazeDevice 读联合位姿。要求扩展、授权、有效头姿、设备启用、位置和旋转跟踪标志、时间及数值有效。仅用 trackingOrigin 转世界坐标一次。丢失信号不会改用头向。HeadDirection 和 SimulatedMouse 单独标记。 |
| 时钟 | time_s 是 Unity 单调时钟的本地回调时间。OpenXR 样本的 source_time_s 是 Input System 最近更新时间，手部行保留发布者原始时间。二者不等价于眼部摄像头曝光时间。重复设备更新时间的多个渲染帧不能算作多次独立硬件采样。 |
| 方向处理 | 原始方向用于统计。交互方向可选原始、5 帧均值、6 Hz EMA、One Euro，后者最小 1.5 Hz、导数截止 1 Hz、β 为 3。失追、跨来源、超过 150 ms 间隙后重新初始化。 |
| 注视 | I-VT 计算世界方向相邻帧角速度，低于 30°/s 连续 100 ms。I-DT 在 100 ms 滑窗按首方向构建局部角坐标，水平和垂直极差之和不超过 1.5°。另存眼相对头部角速度。高速段达到 60°/s、持续 12 至 120 ms、首尾位移至少 1°才作为扫视候选，头动也可能造成候选。 |
| 选择 | 目标连续命中 500 ms 标记锁定，默认停留 800 ms 确认一次。短时丢失暂停计时，超过 250 ms 清空，恢复帧不得触发。两者与注视事件分列。BCI 使用 SubmitBciConfirmation(targetId, monotonicSeconds)，要求同一目标、当前停留内、150 ms 内且不可重复。 |
| 测量 | 九点角误差取原始方向与眼到刺激方向夹角均值。偏移取射线与目标平面交点至目标距离。散布是角残差距均值的均方根，精密度另列相邻帧角位移 RMS。离线静态 RMS 排除跨区域和无效对。追踪滞后在 0 至 500 ms 按 10 ms 搜索最小方向平方差，静止或资料不足留空。 |
| 三维目标 | 先直接光线检测。未直接命中有效物体时使用半径 24 mm、角范围 2° 的球扫，复查到表面的遮挡，按角距、既有停留和最近手腕接近方向评分。该得分只影响候选高亮。隐藏物体不参与目标评分。热图按原始交点累计 20 mm 世界体素的秒数，跨无效帧及长间隙不积分。 |
| 眼手指标 | first_fixation 按同一原始物体持续命中 100 ms 回溯起点。首个 5 mm 腕位移作为伸手开始。下一次物理约束取得前 800 ms 内有持续注视才进入一致率分母。记录同物体 150 ms 内的最近原始命中与指尖 Down 距离。非目标占比包含未命中时间。每 10 mm 以上位移段转角达到 60° 记一次腕轨迹方向改变代理。没有任务尝试分母时仅计实际约束次数。 |

阈值均为可调整的工程初值。眼动分类、辅助命中、方向改变代理和演示结果未做临床验证。原始方向指 OpenXR 提供的估计位姿，不含眼球图像、瞳孔直径或独立左右眼数据。

### CSV 主要字段

- 每段以 begin、end 包围。sample 行的 origin、dir 和 raw_hit 为原始世界射线及交点，filtered_d、target_id 和 point 为交互结果，raw_target 与 locked_target 分别记录直接命中和锁定。单位为米、度和秒。头部四元数顺序为 x、y、z、w。未取得真实头部跟踪时 head_tracked 为 0，记录的是相机姿态。
- region 行保存每点统计，select 记录确认方法与对错，heat_voxel 的 point 是体素中心，dwell_s 为累计秒数。contact_Down 的 point 为接触点，offset_m 是配对成功的眼手空间距离。constraint_acquired 来自已有所有权和物理约束共同生效。task_hold 仅表示日常活动道具持有。空值代表缺测。
- 位置和源时钟通过 CSV 保留到小数点后六位。独立 Python 复算给出 I-VT 分歧帧数、角速度及角误差差值，阈值边界可能受舍入影响。

## 工程入口

Unity 菜单 Neuralife → Eye Tracking → Open lab。独立场景位于 `Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity`。运行时代码位于同级 Runtime。接入点为 `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspGaze.cs`，只读取已有事件，不调用抓握、关节或执行器写接口。

运行 Build Windows demo 构建桌面版。切换 Android 后运行 Build PICO APK，配置方法会保留控制器并检查 EyeGazeInteraction、HandTracking、PICOFeature 和 PICO4ControllerProfile。输出位于 BuildOutput/EyeLab。Windows 默认未启用自动 XR，若本机没有 PC OpenXR 运行时，桌面使用鼠标或相机方向。测试程序集为 Neuralife.EyeTracking.EditTests 和 Neuralife.EyeTracking.PlayTests。Python 测试执行 `python -m unittest discover -s Tools/EyeTracking`。

更多来源、软件版本和跨工程迁移边界见 [参考与移植边界](参考与移植边界.md)。
