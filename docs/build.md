# 编译和测试 · Build and test

Use Windows x64 with .NET Framework 4.8 and a Windows 10 or 11 SDK installed in its default location. The script uses the Framework C# compiler, WPF and the SDK's Windows.winmd. No NuGet restore is required.

在源码根目录用 PowerShell 构建。正式版和模拟测试版使用不同文件名。

```powershell
.\build.ps1
.\build.ps1 -Checks
.\Checks.exe --test | Out-String
.\Checks.exe --smoke | Out-String
```

| Command | Behavior |
| --- | --- |
| `Luma.exe --check` | Lists camera names, desktop availability and current brightness. No image capture or brightness write. Pipe to `Out-String` in PowerShell |
| `Checks.exe --test` | Exercises scheduling, calibration, stability checks and settings round trips. Renders a sample WPF window to `layout.png` |
| `Checks.exe --smoke` | Runs the tray loop with simulated readings and screen writes. Exercises unlock, undo and hotkey messages. Requires an interactive desktop with F2 available |
| `Luma.exe` | Production app. Manual or scheduled measurements use the actual camera and adjustment can change the panel brightness |

测试前从托盘退出正式版，避免 F2 冲突。测试版的模拟结果不能证明具体设备可写入亮度。实机验证时先点「只测光」，随后按 F2 检查亮度回读，最后点「撤销调节」。

## Code map

- [Main.cs](../Main.cs) handles the tray, settings, F2, unlock and power events, scheduling, calibration and brightness transitions.
- [Capture.cs](../Capture.cs) implements camera sampling, frame stability checks and WMI panel access.
- [Panel.xaml](../Panel.xaml) defines the Chinese settings window.
- [build.ps1](../build.ps1) embeds the window, icon and manifest in the executable.

The production binary is unsigned. Compiler metadata can vary between builds. Use the checksum published with each release to verify the downloaded asset.
