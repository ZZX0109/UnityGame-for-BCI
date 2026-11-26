# 橙色与暖白主题 · 2026-11-18

用户从三张概念图中选择橙色方案。本轮落地 Unity 桌面场景与 UI，不把 AI 概念图作为运行证据。

## 改动

- 机柜、圆盘、控制台、招牌和装饰统一橙色；四个关卡使用同一橙色体系，保留材质 GUID 和任务对象身份。暖白机柜搭配较浅的墙面和地板，降低阴影强度，并根据真实渲染调整环境光，避免首轮过曝。
- 默认观察位置改为稍远的三分之四视角，仍可右键自由环绕。招牌移除固定 `01 / 03`。
- 左上卡片统一展示目标和次数；右下仅保留主要动作和说明入口，暂停移至右上。统一暖白圆角面板、深橙按钮与深棕文字。详细接触信息保留在展开状态。
- 侧面画中画给标题独立留白，修复 AspectRatioFitter 忽略原有边距导致的标题压图。结束态补齐与 Enter 行为一致的“相同布局重新练习”。
- 修正资源准备入口仍要求三个关卡、截图测试仍要求十二张图片的过时判据，使其匹配现有四关。
- 保留已存在的 PICO 适配；生成器保留其程序集引用。补齐其新增中文字符，源字体 SHA-256 与已有清单一致；修正 `AddAction` 的命名参数为当前已安装 Input System 1.8.2 的 `expectedControlLayout`。

## 本轮验证

预先记录的验收步骤、初始 diff 和状态位于 `BuildOutput/OrangeTheme-20261118/`。

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| Python 工具回归 | 60/60 | `SourceChecks-reviewed/03.log` |
| 资源、字体、生成器一致性 | 通过 | `SourceChecks-reviewed/summary.json` |
| 场景物理/任务与 HEAD 比较 | 58 个组件及祖先位姿不变 | `verify_presentation_physics.py --baseline-ref HEAD` |
| Unity 原生 EditMode，游戏测试 | 59/59 | `Desktop-EditMode-final.xml` |
| Unity 原生 PlayMode，Canvas 生命周期与橙色主题渲染 | 2/2 | `Desktop-PlayMode-reviewed.xml` |
| C01–C04 场景含 HUD、1280×720/120% 字号、PIP、暂停 | 7 张实际渲染，已检查 | `Visual/*.png` |
| 运行资产与工作区一致性 | Assets 文件哈希无差异 | `desktop-validation-source-hashes.json` |

图像通过实际 Unity `Camera.Render` 生成，并在采集时把同一运行态 Canvas 临时设为 ScreenSpaceCamera，结束后恢复原 Overlay 模式。它们不是 AI 图，也不是系统桌面截图；不能代替真实鼠标、DPI、窗口缩放、声音或头显验收。第一次渲染暴露的亮部过曝和 PIP 标题压图已修正并重新采集。

## 验证环境与边界

原工程首次启动因 PICO SDK Git 下载 early EOF 退出。原始日志保留在 `EditMode.log`。使用 `DesktopValidation/` 独立副本验证，游戏 Assets 与工作区逐项哈希一致；仅在该副本移除 PICO 厂商 SDK Git 依赖并禁用正在开发中的 PICO Editor/Tests 程序集，保留实际 XR Runtime 和其 Unity 依赖。因此上述通过只覆盖桌面游戏，不表示原工程 PICO 集成、Android 或头显已通过。原工程的 manifest 未因本次隔离验证被删除依赖。

一次 EditMode 启动撞上前一测试进程仍在退出的项目锁，未执行测试；已等待/结束本任务的验证进程后重跑，最终 `Desktop-EditMode-final.xml` 为有效 59/59 结果。

没有构建 Windows EXE、覆盖 Neuralife 正式宿主、修改 QML 游戏或标记整款游戏全量 PASS；已有 C03 出口边缘和长时压力待办不由本次画面验证关闭。当前模型仍为现有实时模型，并未把概念图中的毛绒资产自动替换进游戏。

## 复验命令

```powershell
python Tools/run_source_checks.py --output BuildOutput/OrangeTheme-next/SourceChecks
python docs/Game02_ClawMachine/verify_presentation_physics.py --baseline-ref HEAD
```

原工程依赖可用后，使用 Unity 2022.3.62f3c1 运行 `ClawOrangeThemeTests`、`ClawCanvasSmokeTests` 与 EditMode；新增渲染测试默认输出在 `BuildOutput/OrangeTheme-20261118/Visual/`，再次采集前另存本轮证据。运行完整 Game View 采集时使用 `Tools/run_visual_capture.py --game claw`。
