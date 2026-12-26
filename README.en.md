# Shiguang · Webcam auto brightness for Windows laptops

[简体中文](README.md) · [Download Luma.exe](https://github.com/shuipashui/shiguang-auto-brightness/releases/latest/download/Luma.exe) · [Release notes and checksums](https://github.com/shuipashui/shiguang-auto-brightness/releases/latest) · [Build from source](docs/build.md)

Shiguang estimates ambient light with a webcam and adjusts your laptop's built-in display. It works without a dedicated ambient light sensor. By default, the camera opens once, five seconds after you unlock Windows, then closes. Press **F2** to adjust again whenever the lighting changes.

Windows 10 / 11 x64 · Chinese interface · Portable executable · Local processing

## Quick start

1. Download **Luma.exe** from [Releases](https://github.com/shuipashui/shiguang-auto-brightness/releases/latest) and run it from a permanent folder. The executable is unsigned. Compare its SHA-256 hash with the published checksum.
2. Click **只测光** (measure only). The camera light may turn on briefly. The display stays at its current brightness.
3. Set a comfortable brightness using Windows. Within five minutes of measuring, click **记住当前亮度** (remember brightness). Repeat in both a bright and a dim room.
4. Press **F2** or click **测光并调节** (measure and adjust). Use **撤销调节** (undo) to restore the previous setting.

> F2 is a global shortcut by default and takes over Rename in File Explorer. Clear **F2 测光并调节** to release it. Pausing automation still allows manual shortcuts.

<p align="center"><img src="docs/shiguang.png" alt="Shiguang settings with unlock-only mode, global F2 and example calibration data" width="420"></p>

| Mode | Camera behavior |
| --- | --- |
| 仅解锁时 · On unlock | One reading after a lock and unlock. No capture on launch, initial sign-in or wake alone. No automatic retry. |
| 定时采集 · Interval | Every 30 seconds to 60 minutes. Optionally measure on unlock or skip scheduled readings on battery. |
| 仅手动 · Manual | Only on demand via the window, tray menu or enabled F2 shortcut. |

Close the window to keep the tray app running. Right-click its icon and choose **退出** to exit. **登录后在托盘启动** starts it at sign-in and is off by default.

## Hardware and limits

Requires .NET Framework 4.8, a webcam accessible to desktop apps and a built-in panel exposing WMI brightness controls. External HDMI and DisplayPort monitors are unsupported. Check both interfaces in PowerShell.

```powershell
Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorBrightness | Select-Object Active, CurrentBrightness
Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorBrightnessMethods | Select-Object Active
```

Look for an active entry in both results. The camera reading is a relative value from 0 to 255. Exposure, backlighting and camera angle matter. The app checks the last 11 frames for drift and skips very dark, overexposed or unstable readings. Calibrate again after switching cameras.

## Privacy and removal

[Capture.cs](Capture.cs) requests video only. Frames are processed in memory and discarded. The app has no network upload, microphone capture or image storage. Preferences, camera selection and calibration are stored in `%LOCALAPPDATA%\Shiguang\settings.xml`. To uninstall, disable sign-in startup, exit from the tray and remove the executable. Delete the settings file if you also want to clear preferences.

[Report an issue](https://github.com/shuipashui/shiguang-auto-brightness/issues/new/choose) with your Windows version, display type, trigger and status message. Please omit photos, device IDs and personal paths.
