# R24 Windows x64 player build receipt

- Unity: `2022.3.62f3c1` (DX11), R24 worktree `codex/h12-005-r24-interactive-input`.
- Build entry: `Neuralife > Experiments > Build Dexterous Input Lab Player...`.
- Scene list passed to `BuildPipeline.BuildPlayer`: only `Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity`.
- Target: `StandaloneWindows64`.
- Result: `Succeeded`; Unity Editor.log reported total player size `98,689,841` bytes.
- Executable: `C:/Users/Ait/Desktop/Neuralife-R24-build-20261208/DexterousInputLab_20261208_023635.exe` (`666,624` bytes).
- Executable SHA-256: `059C313352892718258A120B87BDC6FC7C23CE67181084ABE14F86F204F5DDDB`.
- The player launched as `Game04-VirtualHand`. Its ready-screen screenshot is `r24-windows-player-launch.png` (`349,646` bytes; SHA-256 `9FCE18611C86DA21C3536FC8FFDE9CF9F3EAF6BDA67B457883EA1D7FA391DDB9`). The UI Screenshot button saved the original in `C:/Users/Ait/AppData/LocalLow/DefaultCompany/Game04-VirtualHand/DexterousInputLab/`.
- The launched player's `Player.log` contained no lines matching `error`, `exception`, or `failed` at capture time.
- This screenshot verifies the built executable opens the lab scene and presents the interactive controls. It does not record a successful text entry from the standalone process. Successful manual two-finger, two-target input remains evidenced by `r24-manual-two-finger-two-target.json` and its matching PNG.
- `ProjectSettings/EditorBuildSettings.asset` was left unchanged. Unity temporarily added an OpenXR loader to `ProjectSettings/ProjectSettings.asset` during the build; that shared setting was restored exactly to the initial committed content afterward and has no remaining Git diff. The lab is built explicitly by the task-owned menu entry instead of being added to the shared project's default build-scene list.
- The built player is outside the repository/worktree and is not part of the Git commit.
