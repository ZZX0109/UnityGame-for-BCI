# 增量整合

1. 先使用 `python -B Maintenance/check_updates.py --fetch` 核对 origin、工作树修改与已锁定版本。省略 --fetch 可离线比较。没有自动合并，遇到项目负责人正在写的分支只记录来源和内容，不在其目录运行 Unity。
2. 在清单指定的 integration/neuralife-* 本地分支上增量移植，每个工程单写入者。记录原提交。用 git merge-tree --write-tree --name-only 预演，先看共同祖先及两边独有代码，不整侧覆盖 Unity 资源。用 git diff --name-status 检查证据更新是否触及源码/配置。保留既有 GUID、包锁、XR 启动和场景默认值。
3. 编辑器路径、工程、构建入口、已发现用例和已知失败见 versions.json、integration-report.md 与 Evidence/<模块>/module.json。先检查 Temp/UnityLockfile，编译与相关 EditMode、PlayMode 分开运行。按 XML 实际发现数和进程退出码判定。保留失败原始记录。构建运行到新的候选目录，绝不在未通过时替换可用程序。不得写入设备。
4. 复验通过后，将对应模块的 module.json 更新为完整 base、head、buildHead、evidenceHead、source、scene、scenes、exe、tests、limits、how、changes 和实际 evidence。跨分支变更写 ports（键为分支名，值为完整 SHA）。新增来源需同步 refresh.py 的 origins 与来源清单。仓库变更与新的验证批次分别记录，保留旧证据与旧版本的回退引用，不提交原始日志/数据或构建缓存。
5. 运行 `python -B Maintenance/refresh.py` 重查场景与清单，生成 START_HERE.md 和 versions.json。它只接受与回执相符的集成 HEAD。跨机可加 --trees 和 --editor 指定工作树父目录及 Unity.exe。使用 `.\Open-Neuralife.ps1 -Module desktop -DryRun` 及 -Editor 核对，再从全新目录启动程序。仅做本地提交。不要改 main、强推或删除任何历史目录。

发布前将自建测试输出按原路径归档到 Evidence 对应目录，核验工作树无新增修改。维护回执时同步写明 APK 的 apk、apkHead 和 apkScene。若 Windows、APK 或复测使用不同提交，分别填写，切勿将新提交套用旧结论。每轮复核后更新 integration-report.md 的失败项、证据位置和残留风险。
