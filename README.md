# 拾光 · Windows 笔记本自动亮度调节

[English](README.en.md) · [下载 Luma.exe](https://github.com/shuipashui/shiguang-auto-brightness/releases/latest/download/Luma.exe) · [版本与校验值](https://github.com/shuipashui/shiguang-auto-brightness/releases/latest) · [常见问题](docs/guide.md) · [反馈问题](https://github.com/shuipashui/shiguang-auto-brightness/issues/new/choose)

没有环境光传感器的笔记本，也能用摄像头估计周围明暗。拾光默认在 **Windows 解锁 5 秒后测光一次**，调整内屏亮度并释放摄像头。坐到窗边或关灯后，按 **F2** 就能再调一次。

Windows 10 / 11 x64 · 中文界面 · 单文件免安装 · 本地处理

## 第一次用，先试「只测光」

1. 从 [Releases](https://github.com/shuipashui/shiguang-auto-brightness/releases/latest) 下载 **Luma.exe**，放到固定文件夹后双击。程序未签名，下载页提供 SHA-256 校验值。
2. 点 **只测光**。摄像头指示灯可能短暂亮起，屏幕亮度保持不变。
3. 用键盘或系统滑块把屏幕调到舒服的亮度，在测光后 5 分钟内点 **记住当前亮度**。建议白天、晚上各做一次。
4. 按 **F2** 或点 **测光并调节**。不满意时点 **撤销调节**，可恢复本次运行中上一次调节前的亮度。

> **F2 默认全局生效**，会占用资源管理器的重命名键。在「何时测光」里取消勾选「F2 测光并调节」即可释放。暂停自动调节时，F2 仍可手动触发。

<p align="center"><img src="docs/shiguang.png" alt="拾光中文界面，展示仅解锁时测光、F2 快捷键、亮度范围和两个校准点，数据为示例" width="460"></p>

## 选一个适合你的模式

| 使用场景 | 选择 | 摄像头何时开启 |
| --- | --- | --- |
| 回到座位后自动适应光线 | **仅解锁时**（默认） | 锁屏再解锁后测一次。首次登录、单纯唤醒均不触发，失败不重试 |
| 房间光线经常变化 | **定时采集** | 间隔 30 秒至 60 分钟。可选解锁加测、电池供电时暂停定时采集 |
| 希望自己决定何时测光 | **仅手动** | 只响应按钮、托盘菜单或已启用的 F2 |

关掉窗口后程序留在系统托盘，右键绿色太阳图标可退出。**登录后在托盘启动**默认关闭，开启后只负责启动程序。

## 支持哪些设备？

需要可用摄像头、.NET Framework 4.8，以及通过 Windows WMI 提供亮度控制的笔记本内屏。**不支持 HDMI、DisplayPort 外接显示器**。下载前可用[只读命令检查兼容性](docs/guide.md#检查内屏)。

读数 0–255 表示画面的相对明暗，无法直接换算成照度值。镜头方向、逆光和自动曝光都会影响结果。拾光检查最近 11 帧是否稳定，持续过亮、过暗或波动明显时保留原亮度。校准后，读数超出已知范围时会限制亮度变化。

## 隐私与源码

测光进程只请求视频，在内存里计算亮度。程序不录音、不保存照片、不上传数据。设置保存在本机，包含偏好、相机选择和校准数值。[查看测光代码](Capture.cs) · [查看亮度和快捷键逻辑](Main.cs)

[使用、排障与卸载](docs/guide.md) · [编译与测试](docs/build.md) · [更新记录](CHANGELOG.md)
