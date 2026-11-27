# JBL USB Volume Control (`ZgmicroSoftVol`)

[![Build & Cloud Release](https://github.com/todaroroad/jbl-usb-volume-control/actions/workflows/release.yml/badge.svg)](https://github.com/todaroroad/jbl-usb-volume-control/actions/workflows/release.yml)
[![Latest Release](https://img.shields.io/github/v/release/todaroroad/jbl-usb-volume-control?label=release)](https://github.com/todaroroad/jbl-usb-volume-control/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011%20(x64)-0078D4)](https://github.com/todaroroad/jbl-usb-volume-control)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](./LICENSE)

专为 **JBL Flip 6 USB 有线模式（`Zgmicro AUDIO`，`VID_0AC8&PID_9628`）** 及同类 USB 音频设备打造的 Windows 轻量托盘音量控制器。

---

## 为什么做这个工具

JBL Flip 6 开启 USB 有线音频模式连电脑后，会暴露一个名为 `Zgmicro AUDIO` 的 USB 声卡。它有两个非常棘手的固件问题：

1. **系统音量滑块失效、一开声就是满音量炸耳**：固件向 Windows 上报的硬件音量范围步进为 `0.00 dB`，系统自带滑块拖动几乎没有线性衰减；如果套 Voicemeeter 之类虚拟声卡，在多核 / 双 CCD 平台上长时间运行又容易出现底噪或破音。
2. **电脑睡眠唤醒或重启后 USB 声卡假死无声**：唤醒后声卡仍在设备列表里，但音频流握手返回 `waveOutOpen rc=6` 无声，常规做法只能弯腰拔插 USB 线。

`ZgmicroSoftVol` 直接把声卡保持在物理直通状态，在 Windows CoreAudio 会话层接管所有播放流的软件增益，并把防掉钩滚轮调音、热键接管和睡眠自愈整合成一个约 **40 KB、零第三方依赖** 的原生 Win32/C# 托盘程序。

---

## 核心特性

- **四档底盘预衰减 + 细腻音量曲线**：支持 `-24 dB`（深夜极轻）、`-18 dB`（桌面默认）、`-12 dB`（适中）、`-6 dB`（偏响）四档硬件增益天花板压低，再叠加 `0% ~ 100%` 平方感知音量曲线；新打开的浏览器标签页或播放器会通过 `IAudioSessionNotification` 毫秒级自动压低，绝不突然炸耳。
- **任务栏滚轮 + 全局热键零掉钩**：
  - 鼠标移到屏幕底部任务栏直接滚动滚轮即可 `±2%` 调音（全屏游戏 / 全屏视频时自动避让不误拦截）；
  - 接管键盘多媒体音量加/减/静音键，以及 `Ctrl + Alt + ↑ / ↓`（`±3%`）；
  - 低级钩子运行在独立 `Highest` 优先级原生消息泵线程，内部只做纯整数矩形坐标比对，避免触发 Windows 300ms `LowLevelHooksTimeout` 静默淘汰，并在锁屏解锁、显示变更及每 45 秒自动无感重挂守护。
- **无焦点 OSD + 托盘直觉操控**：
  - 调音时在屏幕底部居中显示无焦点深色悬浮提示条（不抢游戏和编辑器焦点）；
  - 左键托盘数字圆标弹出滑块与底盘压低面板，中键一键静音，右键支持开关**开机后台静默自启**、**一键重置 USB 声卡**与**防炸耳自重启**（自重启期间保持压低音量，彻底退出时才恢复 100%）。
- **睡眠唤醒 USB 假死自愈（可选）**：
  - 后台定时用 `waveOutOpen` 探测音频流状态，一旦检测到假死或系统从睡眠恢复，自动触发无 UAC 弹窗的 `pnputil` 软重置任务并重新设为默认输出，不用再拔插数据线。

---

## 快速开始

### 方式一：直接下载云端打包版（推荐）

1. 前往 [**GitHub Releases**](https://github.com/todaroroad/jbl-usb-volume-control/releases/latest) 下载 `JblUsbVolumeControl-win-x64.zip`（由 GitHub Actions 云端自动编译打包，附 `SHA256SUMS.txt`）。
2. 解压到任意固定目录，直接双击 **`ZgmicroSoftVol.exe`** 即可运行。
3. 右键系统托盘里的蓝色数字图标，勾选 **「开机后台静默自启」**。
4. *(可选，强烈推荐)* 如遇到电脑睡眠唤醒后 JBL 无声，右键以管理员身份运行一次 **`Install-ZgmicroAutoHeal-Admin.ps1`**，永久关闭 USB 选择性暂停并注册自动软重置任务。

> **运行要求**：Windows 10 / 11 x64（仅依赖系统内置 `.NET Framework 4.8`，免装任何运行库）。

### 方式二：从源码本地一键编译（无需 Visual Studio）

```powershell
git clone https://github.com/todaroroad/jbl-usb-volume-control.git
cd jbl-usb-volume-control

# 直接调用 Windows 自带 csc.exe 编译生成 bin\ZgmicroSoftVol.exe
powershell -ExecutionPolicy Bypass -File .\Build-ZgmicroSoftVol.ps1

# 启停 / 状态 / 开机自启管理
powershell -ExecutionPolicy Bypass -File .\Manage-ZgmicroSoftVol.ps1 -Action Start
powershell -ExecutionPolicy Bypass -File .\Manage-ZgmicroSoftVol.ps1 -Action Status
powershell -ExecutionPolicy Bypass -File .\Manage-ZgmicroSoftVol.ps1 -Action EnableAutostart
powershell -ExecutionPolicy Bypass -File .\Manage-ZgmicroSoftVol.ps1 -Action Stop
```

### 命令行参数

- `--match <关键字>`：自定义要匹配的声卡名称关键字（默认 `Zgmicro`，也适用于其他同类固件锁死音量的 USB 声卡）
- `--device <MMDeviceId>`：显式指定 Windows CoreAudio 音频端点 ID（可选，默认自动发现活动设备）
- `--enable-autostart` / `--disable-autostart`：开启或关闭当前用户开机静默自启
- `--stop`：通知正在运行的实例优雅退出并恢复各应用会话音量

---

## 目录结构

```text
jbl-usb-volume-control/
├── ZgmicroSoftVol.cs                  # 原生 C# 托盘调音器、CoreAudio 会话引擎与独立低级钩子线程
├── Build-ZgmicroSoftVol.ps1           # 零 IDE 依赖构建脚本（调用系统自带 csc.exe）
├── Manage-ZgmicroSoftVol.ps1          # 进程启停、状态查询与开机自启管理脚本
├── Install-ZgmicroAutoHeal-Admin.ps1  # 管理员一键配置 USB 防休眠与睡眠唤醒软重置自愈
├── Uninstall-ZgmicroAutoHeal-Admin.ps1# 一键卸载 USB 自愈计划任务与系统目录
└── .github/workflows/
    └── release.yml                    # GitHub Actions 云端自动编译与 Release 发布工作流
```

## 本地状态与卸载

- 音量百分比、静音状态、底盘压低 dB 档位与任务栏滚轮开关保存在 `%LOCALAPPDATA%\ZgmicroSoftVol\volume.txt`。
- 彻底卸载：右键托盘关闭「开机后台静默自启」并退出程序，如曾安装过 USB 自愈任务则管理员运行 `Uninstall-ZgmicroAutoHeal-Admin.ps1`，最后删除程序目录与 `%LOCALAPPDATA%\ZgmicroSoftVol` 即可。

## License

基于 [MIT License](./LICENSE) 开源。
