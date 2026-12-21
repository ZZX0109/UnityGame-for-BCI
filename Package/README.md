# Neuralife Local SDK 1.0.0

面向 Unity 2022.3 的本地仿真和只读观测包。协议 `neuralife/1`。运行库采用 C# 标准库，示例使用内置 IMGUI。无需原工程、硬件、XR、外部 JSON 库或网络服务。只在应用主线程调用。

## 快速运行

1. 在 Package Manager 的加号菜单选 **Add package from tarball**，选择 `com.neuralife.sdk-1.0.0.tgz`。也可用 **Add package from disk** 选择源码包的 `package.json`。使用自定义 asmdef 时加入 `Neuralife.Sdk` 引用。
2. 选择 **Neuralife Local SDK → Samples → Local Replay → Import**。打开导入的 `LocalReplay.unity`，按 Play。Console 依次显示 REST、CLOSE、HOLD、OPEN、STOP，画面显示 5 个事件。可替换 Inspector 的 recording 文本，或按 Replay sample 重放。
3. 跨进程时点 **Receive Python** 和 **Copy folder**，在 30 秒内运行 `python Examples/replay.py "复制的目录"`。客户端和预录 CSV 随完整交付包提供，也可使用 `--csv 自己的文件.csv`。长录制相应提高 `--timeout`。每次点击会生成新的本地会话目录。只用本机私有目录，勿用共享盘。无网络监听。

## 最小 C# 调用

```csharp
using Neuralife.Sdk;
using UnityEngine;

public sealed class HandExample : MonoBehaviour
{
    readonly ILocalLab lab = new LocalLab();
    void Start()
    {
        lab.Received += OnEvent;
        Debug.Log(lab.Capabilities().Length);
        if (lab.Start("trial-1") != "") return;
        string error = lab.Submit(lab.Simulation(0, "right", "CLOSE"));
        Debug.Log(error == "" ? lab.ReadState().phase : error);
    }
    void OnEvent(Frame f) => Debug.Log(Wire.Encode(f));
    void OnDisable() { lab.Received -= OnEvent; lab.Stop(); }
}
```

回放时把 Submit 换成 `lab.LoadReplay(recording.text, "right")`，在 Update 调用 `lab.Advance()`。仿真与回放互斥，切换前 Stop 再 Start。调用返回空串表示成功。Read(device, hand, out frame) 无观测返回 missing_device。ReadState() 分开提供 observations、intent、simulatedClosed 和错误，停止时清空。Subscribe 使用 Received 的 += 和 -=，订阅生命周期由宿主管理。断连调用 Disconnect，恢复后 Start 并新建时钟映射。Stop 可重复调用。普通停止直接清空，录制末尾的 STOP 另发一次事件。

## 接入约束

- 设备共五类，virtualHand 支持仿真和抓握观察，gaze、eeg、glove、rh5 只读。observed 表示本会话收到观测。hardwareWrite 恒为 false。仿真闭合不产生抓握、物权或任务分数。
- 用 NewFrame 创建当前会话头，Adapters.Original 标注原始时钟及来源，按已知锚点用 Adapters.ToSessionSeconds 换算 sampleTime。缺少同步关系时保留到离线处理。向 Observe 提交 Adapters.Glove、Gaze、Eeg、Feedback 或 Grasp 的结果。随附的 HostBindings.cs 仅在对应原宿主中启用。
- 录制文件首行是 `R2_INTENT,0,PRED`，任务取 0–4，来源为 SIM、FAULT、CUE 或 PRED。后续每行依次为从 0 开始的序号、毫秒偏移和命令。首条为 0 毫秒的 REST，末条为 STOP，相邻间隔 1–200 毫秒。SDK 按历史回放标识，不能将公开数据当成现场意图。
- 会话时钟采用单调秒。超过 250 ms 的请求会被拒绝，回放调度间隔超过 250 ms 会撤销会话。没有信号时不填零。详见完整交付目录的 API.md、Examples 和 Tests。
