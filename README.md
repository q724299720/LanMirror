# LanMirror 局域网投屏 (Android → Windows)

[![Build & Release](https://github.com/q724299720/LanMirror/actions/workflows/build.yml/badge.svg)](https://github.com/q724299720/LanMirror/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/q724299720/LanMirror)](https://github.com/q724299720/LanMirror/releases)

一款轻量、低延迟、无需账号、无需 Root、完全运行在局域网（或 USB 数据线）的 **Android → Windows 投屏与反向控制工具**。

---

## 核心特性

### 1. 低延迟音画投屏
- **60fps H.264 + 48kHz Opus 立体声**：动态画面最高 60fps，静屏自动降为 15fps 省电降温；横竖屏切换自动按手机真实比例去黑边放大，无需中断会话。
- **防音频时间戳漂移与 WebRTC 低延迟优化**：内置 `AudioTimestampTracker` 防止长时间运行后 `AudioRecord` 溢出导致音画漂移；“手机播放”模式自动解绑静音音轨同步；内置高延迟看门狗与一键“重连画面”。
- **Wi-Fi 闪断自动重试**：短时网络抖动保留系统屏幕共享授权并自动重连推流。
- **三档画质 + 实时码率调节**：支持流畅省电（720p/30fps/2M）、均衡高清（1280p/60fps/4M）、超清高码（1280p/60fps/6.5M），投屏中可随时在线调整码率。
- **声音路由与独立音量**：一键切换“电脑播放 / 手机播放”，支持电脑应用内独立音量滑块；停止投屏自动恢复手机原媒体音量。

### 2. 电脑反向控制与效率交互
- **完整鼠标与手势映射**：左键点击/连续拖动、**滚轮上下翻页**、**`Ctrl + 滚轮` 双指缩放**、**右键返回**、**中键主页**，以及多任务 / 下拉通知栏 / 手机音量加减。
- **电脑文字输入 & 剪贴板同步**：支持在电脑直接输入文字或按 `Ctrl+V` 推送剪贴板文字到手机输入框。
- **双向文件互传**：电脑拖拽文件进窗口即可传至手机 `Download/LanMirror/`；手机 App 内可选任意文件/照片直传电脑。
- **多形态显示**：普通窗口、全屏（`Esc` 退出）、窗口置顶、**精简画中画小窗**、最小化到**系统托盘**与全局**老板键**。
- **一键去黑边截屏 & 任意画面自由录屏**：自动去除编码画布留白，截屏同时保存 PNG 并写入剪贴板；录屏采用 H.264 无损裁剪元数据，不重新压缩画质。
- **模拟息屏 & 手机状态监控**：支持一键将手机调至最低亮度并自动恢复（可选连接后自动开启）；左侧栏实时显示帧率、缓冲延迟与手机电量/充电/机身温度。

### 3. 免折腾连接
- **二维码配对**：一次性短期凭据，过期自动刷新，无需手动输 IP。
- **局域网自动发现 & 信任设备免扫码一键直连**：电脑通过 UDP 8788 广播局域网信标，首次连接弹窗确认并记住设备后，后续点一下即可直连。
- **USB 极速有线模式**：支持通过 `adb reverse` 走 USB 数据线直连，彻底绕开 Wi-Fi 干扰。

### 4. 抖音智能保存与快捷工作流
- 支持作品原视频/整套图集解析下载、批量粘贴链接排队下载、直播自动清屏录屏。
- 支持已保存作品自动去重、保存历史列表（双击打开 / 一键提取 MP3 音频）、文件名带标题、配套文案 `.txt`、按日期/类型自动归档、自定义自动划动倒计时（3–120 秒）、多组全局快捷键与录屏定时停止/分段保护。

---

## 架构概览

```text
Android 端 (MediaProjection + RootEncoder + AudioPlaybackCapture + 无障碍控制)
   │  RTSP/TCP (H.264 + Opus) & HTTP Keep-Alive 控制/文件通道（共用 TCP 8787，支持 USB adb reverse）
   ▼
Windows 端 (.NET 10 WinForms + Kestrel 代理 + 本机 MediaMTX + WebView2 WebRTC 播放器)
   └─ 仅 8787 对局域网开放；MediaMTX / WebRTC / API 均只监听 127.0.0.1
```

---

## 快速开始

### 方式一：直接下载预编译版本（推荐）
前往 [GitHub Releases](https://github.com/q724299720/LanMirror/releases) 下载最新版本的：
- `LanMirror-Windows-x64.zip`（解压完整文件夹后运行 `LanMirror.exe`，已内置 .NET 运行时、MediaMTX 与 FFmpeg）
- `LanMirror-Android.apk`（安装在 Android 8.0+ 手机，应用声音采集需 Android 10+）

> Windows 10/11 x64 需要系统已安装 Microsoft Edge WebView2 Runtime（Win11 默认自带）。

### 使用步骤
1. 手机与电脑接入同一局域网（或插上 USB 线开启 USB 极速通道）。
2. 电脑运行 `LanMirror.exe`，首次弹出 Windows 防火墙提示时允许专用/局域网访问。
3. 手机打开“局域网投屏”，点击**扫码连接**或直接点**一键连接**，允许系统屏幕共享。
4. 如需鼠标反控、模拟息屏或智能保存，在手机 App 内按提示开启“局域网投屏电脑控制”无障碍服务与“修改系统设置”权限。

---

## 从源码构建

### 环境要求
- **Windows 端**：.NET 10 SDK (`win-x64`)
- **Android 端**：JDK 17、Android SDK Platform 36、Gradle 8.13（项目已带 `gradlew`）
- **外部运行时组件**（打包时放入 `.tools/`）：
  - [MediaMTX](https://github.com/bluenviron/mediamtx/releases) Windows amd64 → `.tools/mediamtx/`
  - [FFmpeg](https://www.gyan.dev/ffmpeg/builds/) essentials Windows x64（`ffmpeg.exe`、`ffprobe.exe`）→ `.tools/ffmpeg/`

### 一键构建脚本
```powershell
./scripts/build.ps1 -AndroidSdk "<你的 Android SDK 路径>" -JavaHome "<你的 JDK 17 路径>"
```
构建产物将输出到 `dist/LanMirror-Windows/`，包含 `LanMirror.exe`、`LanMirror-Android.apk` 及完整依赖。

### 自动化测试
```powershell
# Android 单元测试与 Lint
cd android && ./gradlew :app:testDebugUnitTest :app:lintDebug

# Windows 单元测试与回归检查
dotnet run --project tests/QrExpiry
dotnet run --project tests/SmartSaveSmoke
dotnet run --project tests/GlobalHotkey
dotnet run --project tests/WindowLayout
dotnet run --project tests/RecordingCrop -- "<dist/LanMirror-Windows 路径>" "<临时输出目录>"
dotnet run --project tests/ReceiverSmoke -- "<dist/LanMirror-Windows 路径>"
node tests/measure-drag-latency.cjs
```

---

## 安全与隐私说明
- 投屏媒体链路（RTSP/TCP）默认明文运行于局域网内，请仅在可信局域网或 USB 隧道环境下使用，**切勿将 8787 端口映射到公网**。
- 所有控制、文件传输、解析接口均要求单会话随机 `X-Session-Key` 鉴权；MediaMTX 播放与管理 API 仅监听本机回环地址 `127.0.0.1`。
- 应用不依赖任何第三方云端账号，不上传用户画面、声音或隐私数据。

## 开源许可与致谢
本项目集成的第三方开源组件与完整许可证见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 及 `licenses/` 目录。
