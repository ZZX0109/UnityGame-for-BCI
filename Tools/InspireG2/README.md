# Neuralife · RH5DG2 右手台架 · 第六轮离线版

## 第六轮 · 五指自主抓握、六自由度转腕和连续网格碰撞

运行 Windows/InspireG2Lab.exe，点「R6 五指抓取」，选择工件，点「五指自主抓取」。用「接触近景」观察五指负载和转腕。手动操作可以在抓取中心与腕部基座间切换，挡板用于连续网格碰撞试验。全程为软件仿真。

[使用和复验](Round6.md) · [五种工件数据](EvidenceR6/adaptive-audit.json) · [原始录制](EvidenceR6/recordings.zip) · [Windows 画面](EvidenceR6/screens)

## 第五轮 · 自由抓取、连续换指与通孔网格

运行 Windows/InspireG2Lab.exe，点「R5 自由操作」→「通孔球」→「引导全流程 · 可重抓」。点「跟随物体」查看指尖卸载和再次承载。待物体落桌、手指张开并撤离后，再点引导就能从落点重新抓起。也可单独调节抓取中心、掌内偏移、转角、换指和摩擦。右上角「R4 掌内碰撞」保留上一轮实验。

[操作、方法和限制](Round5.md) · [标记球复算](EvidenceR5/sequence-audit.json) · [网格及重抓复算](EvidenceR5/regrip-audit.json) · [场景截图](EvidenceR5/screens) · [四段原始录制](EvidenceR5/recordings.zip)

## 第四轮 · 主动掌内操作和刚体接触

运行 Windows/InspireG2Lab.exe，点击右上角「R4 掌内碰撞」。以三指持球开始，点「读数归零」后可单独平移、旋转或同步调节。选「追踪近景」看接触，选「全景」看手腕。双球、滚筒及斜盒是独立的自由物体实验。仅使用仿真数据。

[操作、算法和局限](Round4.md) · [固定腕位与滚动复算](EvidenceR4/dexterity-audit.json) · [原始轨迹](EvidenceR4/dexterity.csv) · [场景实测截图](EvidenceR4/screens)

第三轮的「进入搬运实验」保留原有平移求解。两个实验可以在同一台架切换，切换会开始新的试次。

## 第三轮 · 可移动物体

在 Windows 选择「进入搬运实验」。先选泡棉或圆柱，点三指捏或包覆，等到显示已抓紧，再依次抬起、右移、放下、松开。想看掉落时，在空中点「滑移慢放」再降低摩擦。按「重置」开始新试次。

[第三轮操作与物理模型](Round3.md) · [六组逐帧轨迹](EvidenceR3/motion.csv) · [独立复算](EvidenceR3/motion-audit.json) · [场景截图](EvidenceR3/screens)

## 保留的第二轮功能

详见 [第二轮交付与复验](Round2.md)，再读 [接触与抓握](GraspReview.md) 及 [严格验收](StrictReview.md)。Results.md 保留首轮历史。

固定夹具与移动物体共用同一离线台架。统一版采用天工右手运动链，32 个 STL 和七轴臂网格通过[本机模型目录](../../Docs/Integration/DEVICE_SUPPORT.md)加载。功能分支仅保留关节数据、网格摘要和可重现的获取工具。缺少原始网格时提示未加载。所有接触、角反馈和压力条均为软件估计。程序没有机器人通信驱动。

## 三分钟体验

1. Windows 保留整个 Windows 文件夹，运行 InspireG2Lab.exe。需要从工程打开时，在 Unity 2022.3.62f3c1 里选择 Neuralife → Inspire G2 → Open Lab，再按 Play。新场景没有加入旧版场景列表。
2. 手动页拖动下方连续捏合，停在 20%、50%、80%。左列调单关节，点编号查看角差。右键拖动旋转视角，滚轮缩放。青色轮廓只在目标偏离反馈时显示。手动页和 DB8 左侧为示意骨架。关键点和有效裸手页才显示输入点投影。
3. 把捏合调至 0%，点泡棉，保持 26 mm，再缓慢拖至 100%。观察橙色反馈曲线、两枚触觉指示和青色目标。先张开再换厚度或物体，避免把夹具插进已经闭合的手。切换单侧、缺测和断联。灰色为无数据，不能解释为零压力。手动页点任一触觉区域可放置模拟测试探头，点空载退出。
4. 点关键点，查看 40 Hz 确定性合成输入的五档捏合、张开、单指、遮挡和断联。选 B 或 A 后点回开头对照。同一时间轴驱动，目标由人手点计算。选择 DB8 左→右即显式启用镜像。各段按内部时间独立播放。
5. 点录制新段会以当前模式重新开段，结束保存后选择原样回放。录制期间切换输入自动结束本段。回放其他文件时先进入关键点页，在底部文本框粘贴完整 JSONL 路径，再点原样回放或重新计算。样本中 sample.jsonl 为手动台架受阻、松开、失追和模拟断联。points.jsonl 支持 A/B 重算。synthetic-contact.jsonl 用旧录制按钮导入，左右成对，只用右侧 tracked 和 valid。
6. 使用暂停、单帧、倍速和回开头。导出 CSV 读取文本框中的已保存记录，另存新文件。记录目录按钮打开本地目录。手动角输入和 DB8 不通过指腹优化器。重新计算读取原始输入、设置、标定和当前选择的算法，忽略存档目标与反馈。原样回放仅展示存档结果。

7. 第二轮从手动页选择「接触几何」。先「预备」待到位再「擦边」，观察食指 1.60 mm。先「捏合起点」再「两指」或「三指」。先「张手起点」再「圆柱包覆」。每次回起点、等到位、再发新动作。「释放」回到全零。直径和偏心单位均为 mm，按按钮循环，重新发起对应动作才会生效。右侧圆柱按钮保留短圆柱夹具。

## 追踪与标定

PICO 安装包采用独立应用 ID com.neuralife.inspireg2，启动进入右手 OpenXR 动态输入。需设备实际支持并启用裸手，保持手腕和五指可见。显示台架、追踪状态和模拟间距。头显版本聚焦实时输入，不提供 Windows 调参面板。无头显时选择 PICO 应显示无实时右手，不回退到模拟输入。未测设备稳定性与帧率。头显进入空载，默认不写文件。头向准星停留 1.35 秒选 ARM RECORD，再在 8 秒内移到 CONFIRM REC 并停留确认。STOP + SAVE 停止保存，USE FOAM / USE AIR 换夹具，RECENTER 重置观察方向。切至后台将停止录制，恢复后需重新授权。头向准星不使用眼动。

Windows 有原始点时可在「标定」页依序采集张手、半握、舒适屈曲、侧摆、对指，标定按输入来源匹配。每姿势至少 8 个不重叠稳定帧，整组通过才生效。采集波动过大、顺序颠倒或端点过近会拒绝，保留上一份配置。旧默认 bench-v1 兼容，缺采样证据的旧自定义标定需重新采集。恢复默认后点保存可覆盖本机 profile.json。采集以本地 application.persistentDataPath/InspireG2 为根目录。请勿公开个人记录。外部事件 Session.Mark 仅注记选择、确认、张开、闭合、静息，不发出动作。

## 复建和测试

第三轮基线 647b50f87c7687373496fa6ac7e7a6801ce96ed3。运行时无新增包。使用现有 glTFast 压缩包、OpenXR 1.11.0、XR Hands 1.4.3、锁定 PICO SDK。首次 Unity 导入仍需要现有包缓存或网络。离线体验可直接用已构建程序。

在仓库根目录执行下列命令。可选获取步骤从固定提交下载到 Library，核对全部摘要后写入本地 G2Geometry.bytes。关闭 Unity 再生成。自备 Python 3.10+，只有外部复算需要 NumPy，选做 HDF5 检查需要 h5py。

```powershell
python Tools/InspireG2/fetch_model.py
$u='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe'
$env:G2_SHA=git rev-parse HEAD
New-Item -ItemType Directory -Force Results/InspireG2
function Invoke-G2Editor([string]$options) {
    $p=Start-Process -WindowStyle Hidden -FilePath $u -ArgumentList ('-batchmode -projectPath "'+$PWD.Path+'" '+$options) -PassThru
    $p.WaitForExit()
    if($p.ExitCode -ne 0){throw $p.ExitCode}
}
Invoke-G2Editor '-buildTarget Win64 -quit -executeMethod Neuralife.G2.Editor.Build.Twice -logFile Results/InspireG2/gen.log'
Invoke-G2Editor '-buildTarget Win64 -runTests -testPlatform EditMode -assemblyNames "Neuralife.InspireG2.EditorTests;Neuralife.VirtualHand.BareHandFreedom.Tests" -testResults Results/InspireG2/edit.xml -logFile Results/InspireG2/edit.log'
Invoke-G2Editor '-buildTarget Win64 -runTests -testPlatform PlayMode -assemblyNames Neuralife.InspireG2.PlayModeTests -testResults Results/InspireG2/play.xml -logFile Results/InspireG2/play.log'
python Tools/InspireG2/analyze.py Results/InspireG2 Library/RH5DG2-source/right.urdf --strict
Invoke-G2Editor '-buildTarget Win64 -quit -executeMethod Neuralife.G2.Editor.Build.Windows -logFile Results/InspireG2/win.log'
Invoke-G2Editor '-buildTarget Android -quit -executeMethod Neuralife.G2.Editor.Build.Pico -logFile Results/InspireG2/apk.log'
```

Windows 使用 Builds/InspireG2/Windows 的完整目录。Android 构建使用原裸手构建器的独立场景入口，需在独立干净工作区执行，平台切换可能重写 XR 和 ProjectSettings 的序列化内容，检查并恢复本次 Unity 产生的设置差异。记录可见窗口截图时使用启动参数 -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -g2-capture 后接新目录绝对路径。检查图片内容和 XML 实际测试数。
