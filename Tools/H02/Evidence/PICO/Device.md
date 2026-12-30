# LL01-H02 第 7 版 · PICO 安装包检查

本地 H02Profile.apk 已完成离线构建和静态检查。**真机验收待测**。本次未连接头显，未安装、启动或采集程序，也未操作任何实体运动设备。

## 构建与来源

| 项目 | 核对结果 |
| --- | --- |
| 构建时间 | 2026-12-30 12:35:58+08:00 |
| 环境 | Windows 11 x64，Unity 2022.3.62f3c1（1623fc0bbb97） |
| 工具链 | Unity Android Player，OpenJDK 11.0.14.1，NDK 23.1.7779620，SDK Build Tools 34.0.0 |
| XR | Unity OpenXR 1.11.0，PICO Unity OpenXR 1.4.1（3aa3e62bff41df618529eeb60ff02c29a515dafe） |
| 构建入口 | `Neuralife.LowerLimb.Editor.H02PicoBuild.Build`，独立 Android 副本，Unity 退出码 0 |
| 平台 | ARM64，IL2CPP，Burst，OpenGL ES 3，线性色彩，最低 API 29，目标 API 34 |
| 应用 | `com.neuralife.ll01.h02profile`，版本 1.0（1），入口 `com.unity3d.player.UnityPlayerActivity` |
| Unity Build GUID | `8e6fff7c714a49c3a144b21b696e14c7` |
| APK 大小 | 98,132,761 字节 |
| APK SHA-256 | `d9d4e488c4a96be210b4e2e8cc0801de559e76b8f4804ffbd8a9fd4872e806ae` |

构建前从 H02 工作树同步模型、贴图、场景与驱动代码，逐项比对构建副本。构建结束后再次核对下列输入文件的 SHA-256。表中 FBX 摘要对应 Unity 导入前的源文件，APK 中存储的是 Unity 转换后的资源。

| 输入文件 | SHA-256 |
| --- | --- |
| `Models/Female.fbx` | `0b148b2ad0859e887ef170598a6e60fc28a5903a2c23b79702b00cec504c5e12` |
| `Models/Male.fbx` | `e2cab6589209149e3ede738994a6398c6f120d1331e125530731ed84679a5fd3` |
| `Prefabs/Female.prefab` | `548f0062253b5bc5645ff38789fd315898c1daf042c839a45ba4c90163aa7277` |
| `Prefabs/Male.prefab` | `2e97bd1a67b99e5508312c6fca7a9a8838716a9f795a48cf49dc77d37220723e` |
| `H02Studio.unity` | `521247408185cc3b93fb623352f5295a3d1d8d69000eb4ef026b2d7b7338ff41` |

## 离线验证

- 交付 APK 的 SHA-256 与构建产物一致。Android SDK `apksigner verify --verbose --print-certs` 验签通过，1 个签名者，APK Signature Scheme v2，Android Debug 调试证书，RSA 2048 位。仅供测试。证书 SHA-256 为 `7466a71f5d40e99f5a3e1bac1787107baf7e131ad06163768875feca012f632e`。
- `zipalign -c -v 4` 通过。压缩包 279 个条目全部通过 CRC 校验，无重名路径。
- `aapt dump badging` 与 `aapt dump xmltree` 确认 PICO VR 标识，启动配置预加载 UnityOpenXR。权限清单仅含 `android.permission.INTERNET` 与 `com.pvr.tobactivate.permission.AUTH_CHECK`。无眼动、手追、相机或录音权限。Unity 退出后，PICO、OpenXR 和 Player 三项设置文件均与打包前的 SHA-256 一致。
- Unity 场景名表只含 `Assets/LL01H02/H02Studio.unity`。静态检出男女皮肤资源、身体、头发、上衣和短裤的 LOD0–2 名称，以及 `AvatarRigAdapter`、`H02PicoProbe` 和 `h02Capture` 采集标记。以上检查无法验证画面与运行时行为。

## 已知限制

- Unity 提示当前输入处理设置为 `Both`，Android 存在输入兼容性或性能风险。尚未验证头部跟踪和双眼显示。
- 对 APK 内 12 个 ARM64 原生库的 ELF 程序头逐项检查，以下 7 个库的 LOAD 段仅按 4096 字节对齐。ZIP 对齐通过不能证明 16 KB 内存页设备兼容。需在目标设备验证，必要时更新兼容的 XR 或 PICO 原生库并重新打包。
  `libCameraRenderingPlugin.so`、`libPICO_TOBAPI.so`、`libUnityOpenXR.so`、`libopenxr_loader.so`、`libopenxr_pico.so`、`libpvrcapturelib.so`、`libpxrplatformloader.so`。
- 普通启动只显示角色，不会自动采样。专用采集需在已授权的 PICO 上显式启用 `h02Capture`，显示和焦点有效后预热 5 秒。默认采集 1800 秒，覆盖两名角色、步行、深蹲、三种光照、强制 LOD 与距离变化下的自动 LOD。此处是程序设计说明，实际采样尚未进行。操作与解析见工程 `Tools/H02/Perf/README.md`。

## PICO 真机结果

| 项目 | 状态 |
| --- | --- |
| 设备型号、系统版本、目标刷新率 | 未测 |
| 安装、冷启动、双眼画面与头部跟踪 | 未测 |
| CPU 帧时间及主线程耗时 | 未测 |
| GPU 帧时间及 XR 应用 GPU 耗时 | 未测 |
| 平均 FPS、帧间隔 P95、丢帧与刷新率达标情况 | 未测 |
| Draw Calls | 未测 |
| 实际绘制三角面数 | 未测 |
| 纹理内存与总内存 | 未测 |
| 强制 LOD 与自动 LOD 切换 | 未测 |
| 长时间运行稳定性 | 未测 |

尚无真机样本。不能据此判定刷新率达标、训练体验合格或临床有效。
