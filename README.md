# LanMirror 局域网投屏 (Android → Windows)

[![Build & Release](https://github.com/q724299720/LanMirror/actions/workflows/build.yml/badge.svg)](https://github.com/q724299720/LanMirror/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/q724299720/LanMirror)](https://github.com/q724299720/LanMirror/releases)

一款轻量、低延迟、无需账号、无需 Root、完全运行在局域网（或 USB 数据线）的 **Android → Windows 投屏与反向控制工具**。

---

## 核心特性

### 1. 超清低延迟音画投屏
- **原生比例 1080p/2K H.264 High Profile + 48kHz Opus 立体声**：按手机真实长宽比无黑边编码（均衡高清 1920 长边 / 超清原画 2160 长边，0 B 帧零额外延迟），有效画面清晰度提升 2.2–2.8 倍；支持最高 60fps 与机身温度自适应静屏节能（≥39°C 自动降至 15fps 降温）。
- **极速低延迟模式 & 抗卡顿自愈**：WebRTC SDP 音画解耦播放避免音频 NetEQ 波动拖慢画面；开启 RTSP `TCP_NODELAY` 与 DSCP 优先级，并可选局域网 RTSP/UDP 通道（受限时自动回退 TCP）；内置 2 秒视频缓冲快愈、音频冲洗自愈、**智能动态码率（ABR）** 与横竖屏原生高清一键重适配。
- **四档实时码率 + 信任设备无感重连**：支持 2M / 4M / 6.5M / 10M 在线切换且连上自动同步；Wi-Fi 闪断或电脑会话刷新后，信任设备支持后台自动重连。
- **声音路由与独立音量**：一键切换“电脑播放 / 手机播放”，支持电脑应用内独立音量滑块；停止投屏自动恢复手机原媒体音量。

### 2. 电脑反向控制与效率交互
- **完整鼠标与键盘直控**：左键点击/连续拖动、**滚轮上下翻页**、**`Ctrl + 滚轮` 双指缩放**、**右键返回**、**中键主页**；画面聚焦时支持 `↑/↓` 划屏、`Space` 暂停/播放、`Esc` 返回、`Home` 回桌面、`+/-` 调音量、`Ctrl+S` 智能保存。
- **双向剪贴板 & 双向文件互传**：支持电脑发文字/`Ctrl+V` 到手机，以及手机复制文字自动同步回电脑；电脑拖拽文件进窗口传手机，手机亦可一键传文件到电脑。
- **精简界面与多形态显示**：左侧操作栏分「常用操控 / 传输与更多」两页，连接后自动收起二维码为实时状态卡片；支持**真正无黑边横屏全屏**（顶部自动隐藏操作栏，竖屏保持完整画面）、**无边框可拖拽缩放精简小窗**（保留智能保存按钮）、置顶、系统托盘与全局老板键。
- **一键去黑边截屏 & 任意画面自由录屏**：自动去除编码画布留白，截屏保存 PNG 并写入剪贴板；录屏采用 H.264 无损裁剪元数据，不重新压缩画质。
- **模拟息屏、手机状态监控 & 启动检测更新**：一键调至最低亮度省电；实时显示帧率、缓冲延迟、电量/充电/温度；启动异步检测 GitHub Releases 新版本。

### 3. 免折腾连接与首次引导
- **二维码配对 / 局域网免扫码一键直连 / USB 极速有线模式**：支持短期自动刷新二维码、UDP 8788 自动发现信任设备直连，以及 `adb reverse` USB 有线直连。
- **手机端 3 步权限引导清单**：顶部直观展示无障碍 / 录音 / 通知权限状态，缺项一键直达设置，全部就绪后自动折叠。

### 4. 抖音「秒采 + 后台并发队列」保存工作流
- **前后台解耦**：手机端仅耗时 ~1.5 秒采集链接即自动划走下一条，解析与下载（2 作品并发、图集 4 线程并行、失败自动重试、剪贴板监听自动入队）全程后台静默运行并展示真实百分比进度条。
- **缩略图素材库与丰富工具**：支持保存记录封面缩略图预览、关键词搜索/类型筛选、文件大小统计、一键提取 MP3、删除源文件、批量链接入队、自动去重、文案 `.txt`、自动归档与录屏定时/分段保护。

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
dotnet run --project windows/LanMirror.Tests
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
