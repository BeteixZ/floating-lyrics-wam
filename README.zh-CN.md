<div align="center">

<img src="icon.svg" width="112" alt="Apple Music Lyrics 图标">

# Apple Music Lyrics

**为 Windows 版 Apple Music 带来逐字同步的桌面歌词。**

[![最新版本](https://img.shields.io/github/v/release/BeteixZ/floating-lyrics-wam?label=release&color=ff2f5f)](https://github.com/BeteixZ/floating-lyrics-wam/releases/latest)
[![下载量](https://img.shields.io/github/downloads/BeteixZ/floating-lyrics-wam/total?color=ff4f8b)](https://github.com/BeteixZ/floating-lyrics-wam/releases)
[![构建](https://img.shields.io/github/actions/workflow/status/BeteixZ/floating-lyrics-wam/build.yml?branch=main&label=build)](https://github.com/BeteixZ/floating-lyrics-wam/actions/workflows/build.yml)
[![License: MITNC-1.0](https://img.shields.io/badge/license-MITNC--1.0-blue)](LICENSE)
![平台](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)

[English](README.md) · **简体中文** · [繁體中文](README.zh-TW.md)

[**下载**](https://github.com/BeteixZ/floating-lyrics-wam/releases/latest) · [功能](#功能) · [快速开始](#快速开始) · [常见问题](#常见问题) · [更新日志](RELEASE_NOTES.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset=".github/assets/demo-dark.gif">
  <img src=".github/assets/demo-light.gif" alt="纯净模式歌词卡片：逐字高亮、长音发光、翻译与下一句" width="720">
</picture>

</div>

Windows 版 Apple Music 没有桌面歌词。Apple Music Lyrics 提供一个始终置顶、跟随播放进度的歌词浮层：它直接读取 Apple Music 已缓存的歌词，逐字高亮，显示翻译和罗马音；当 Apple 的歌词缺失或不完整时，再从网易云音乐、QQ 音乐和 LRCLIB 补全。

## 功能

**歌词**

- 读取 Apple Music 自身的歌词缓存，包括逐字时间轴、翻译、罗马音、对唱和和声
- 可选联网歌词：网易云音乐、QQ 音乐、LRCLIB，优先选用逐字和翻译覆盖更完整的来源
- 网易云和 QQ 音乐优先使用经 Apple 核实的中国区歌名和歌手名，同一句歌词的简繁体只显示一份
- Apple 有这首歌时，联网歌词会对齐到 Apple 的每行起始时间，修正部分平台歌词提前或滞后的问题
- 严格匹配并校验 Apple 曲目：宁可不显示，也不显示错误的歌词
- 从托盘重新搜索、选择其他版本或导入本地 LRC / TTML，预览随播放更新

**显示**

- 逐字高亮；拖长音的字会像 Apple Music 一样微微放大并发光
- 换行动画流畅，并略早于演唱切换，保证新的一句及时可读
- 对唱时两位歌手的歌词以两行同等大小显示，各自有高亮和翻译
- 罗马音显示在原文下方；日语歌词缺少读音时可离线生成罗马字
- 单行、双行和上下文三种布局

**窗口**

- 纯净模式：无边框歌词卡片随内容自动调整大小，过渡平滑，缩小前会先预判后面几句
- 鼠标穿透、悬停淡化，暂停时自动隐藏
- 支持每显示器 DPI，普通模式与纯净模式分别记住位置

**个性化与隐私**

- 字体（拉丁文、中文、译文可分别设置）、颜色、发光、不透明度和时间偏移，可按歌曲记住偏移
- 界面支持简体中文、繁體中文和英文，可通过 [JSON 语言包](docs/localization.md)扩展（英文文档）
- 通过 GitHub Releases 自动更新：有新版本时托盘提示，一键下载、校验并重启
- 关闭联网功能后可完全离线使用；无需账号、登录或 API Key

## 快速开始

**系统要求：** Windows 10 19041 及以上版本或 Windows 11、Microsoft Store 版 Apple Music，以及 x64 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0)。

1. 从[最新版本](https://github.com/BeteixZ/floating-lyrics-wam/releases/latest)下载 `AppleMusicLyrics-vX.Y.Z-win-x64.zip`。
2. 解压到任意位置，运行 `AppleMusicLyrics.App.exe`。
3. 在 Apple Music 中播放歌曲，歌词就会出现在浮层上；程序常驻系统托盘。

之后程序会自动检查新版本并自行更新：可在托盘中选择**检查更新…**，或等待更新提示。设置保存在 `%LOCALAPPDATA%\AppleMusicLyrics`，更新后保留。（0.9.0 之前的版本没有更新功能，需要先从托盘退出旧版本，手动替换一次文件夹。）

## 使用方法

| 操作 | 方式 |
| --- | --- |
| 显示/隐藏、纯净模式、单行/双行模式、鼠标穿透、设置 | 托盘图标菜单 |
| 移动浮层 | 直接拖动（需先关闭**鼠标穿透**） |
| 重新搜索或选择歌词 | 托盘菜单，关闭鼠标穿透后也可以右键点击歌词 |
| 导入本地歌词 | **托盘 → 选择歌词… → 导入 LRC 或 TTML…**，预览后点击**使用所选歌词** |
| 歌词偏早或偏晚 | **托盘 → 时间校准…**，试听并调整默认值、单曲提前量和设备补偿 |
| 用键盘操作歌词 | **托盘 → 全局快捷键…**，勾选需要的操作并保存。默认全部关闭 |
| 开关逐字高亮、翻译或罗马音 | **设置 → 歌词** |
| 禁止一切联网 | **设置 → 高级** |

全部设置项说明见 [Settings and usage](docs/settings.md)（英文）。

## 歌词来源

播放歌曲时，程序按以下优先级选择能找到的最佳歌词：

| 优先级 | 来源 | 使用条件 |
| :---: | --- | --- |
| 1 | Apple Music（本地缓存） | 已开启的功能（逐字、翻译）覆盖了歌曲的大部分 |
| 2 | 网易云音乐 | 这些功能的覆盖明显更完整，且确认是同一份歌词 |
| 3 | QQ 音乐 | 条件同上，且网易云没有更好的结果 |
| 4 | Apple Music（本地缓存） | 已确认曲目且有逐行时间戳，其他来源可补齐缺失功能 |
| 5 | LRCLIB | 以上都没有时 |

逐字高亮和翻译都关闭时，优先使用已确认曲目且带逐行时间戳的 Apple 歌词。如果 Apple 只有纯文本，程序会查找包括 LRCLIB 在内的同步歌词。网易云或 QQ 替换带时间轴的 Apple 歌词时，需要确认是同一份歌词，并对齐到 Apple 的逐行时间。 [歌词来源、匹配与隐私（英文）](docs/lyric-sources.md)

## 常见问题

<details>
<summary><b>某首歌不显示歌词。</b></summary>

没有可靠匹配时，程序会隐藏歌词。可从托盘**重新搜索歌词**，或打开**选择歌词…**，导入带时间戳的 LRC 或 TTML 文件（最大 2 MiB）。勾选**记住这首歌的歌词版本**后，程序会在本机保存解析副本，移动原文件也不影响使用。选择**恢复自动选择**可取消绑定。关闭联网歌词后，只要启用了缓存，仍可以使用之前下载的歌词。
</details>

<details>
<summary><b>歌词稍微偏早或偏晚。</b></summary>

从托盘打开**时间校准…**。歌词偏晚时增加提前量，偏早时减小。单曲可按 50 ms 微调，点击**跟随默认值**可清除该录音的单独校正。切换音箱或耳机时会自动叠加为 Windows 默认输出设备保存的补偿。如果 Apple Music 单独指定了其他输出，仍按系统默认设备计算。
</details>

<details>
<summary><b>没有翻译或逐字高亮。</b></summary>

这两项都取决于歌词来源是否提供；程序不会自行生成翻译，也不会编造逐字时间。请确认已开启**逐字高亮**和**显示歌词翻译**，并开启联网歌词，以便程序寻找提供这些内容的来源。
</details>

<details>
<summary><b>Windows SmartScreen 提示风险。</b></summary>

发布版本没有代码签名，刚下载的新版本可能触发“Windows 已保护你的电脑”。如果文件来自本仓库的 Releases 页面，点击**更多信息 → 仍要运行**即可。源代码和构建流程均公开。
</details>

<details>
<summary><b>程序跟随了其他播放器或浏览器。</b></summary>

默认只跟随 Apple Music 的媒体会话。高级设置中的**允许非 Apple Music 的媒体会话**会放开限制，因此默认关闭。
</details>

<details>
<summary><b>能离线使用吗？联网时会发送什么？</b></summary>

关闭联网功能和自动检查更新后，程序只读取 Apple Music 的本地缓存，不发送任何内容。开启后，会把歌名和歌手（部分服务还包括专辑和时长）发送给 Apple 的 iTunes Search API 和已启用的歌词服务，并向 GitHub 查询最新版本号。详见 [Network and privacy](docs/lyric-sources.md#network-and-privacy)（英文）。
</details>

## 已知限制

- 仅支持 Windows，且需要 Apple Music 处于运行状态才能跟踪播放。
- 网易云音乐和 QQ 音乐使用的是未公开接口，可能变更、受地区限制或被限流。
- 逐字时间和翻译取决于各来源；缺失或不匹配时会退回普通的逐行显示。
- 纯净模式调整大小时，透明分层窗口在部分显卡驱动上可能出现边缘闪烁。

## 从源码构建

```powershell
dotnet build AppleMusicLyrics.sln -c Release
dotnet test AppleMusicLyrics.sln -c Release --no-build
./build.ps1   # 发布到 artifacts/publish/
```

环境要求、发布目录结构和项目结构见 [Development](docs/development.md)（英文）。

## 参与贡献

欢迎提交 Issue 和 Pull Request。反馈歌词问题时，请附上歌名、歌手和诊断信息（托盘 → **显示诊断摘要**，或通过**查看诊断详情…**打开完整报告）。修改匹配逻辑时请以准确为先，避免在每帧中进行媒体、磁盘或网络 I/O。

## 许可证

本项目自有代码采用 [MIT + NO CLAUDE 许可证（MITNC-1.0）](LICENSE)，源码公开。第 2 条将 Anthropic 及相关方排除在授权范围之外。根据第 2(c) 条，独立用户为自身目的使用代码时，只要用途与 Anthropic 无关，仍可自行选择工具。

QQ 音乐和网易云音乐的移植代码包含源自 LyricsKit 的文件，采用 [Mozilla Public License 2.0](licenses/MPL-2.0.txt)。涉及的文件、固定的上游版本、致谢及源码获取方式见 [Third-party notices](THIRD_PARTY_NOTICES.md)。

软件许可证只适用于代码，并不授予使用音乐服务私有接口的权限，也不授予复制、再分发或商业使用所返回歌词的权利。

## 致谢

灵感来自 macOS 上 [ddddxxx 的 LyricsX](https://github.com/ddddxxx/LyricsX)。QQ 音乐和网易云音乐的集成移植自 [MxIris-LyricsX-Project 维护的 LyricsKit 分支](https://github.com/MxIris-LyricsX-Project/LyricsKit)，其基础为 [ddddxxx 的 LyricsKit](https://github.com/ddddxxx/LyricsKit)。所选基线为 LyricsKit 1.8.3，提交 [`6f071990d0c9c6f48d29284db805990bffb912ed`](https://github.com/MxIris-LyricsX-Project/LyricsKit/tree/6f071990d0c9c6f48d29284db805990bffb912ed)，即维护版 LyricsX v1.8.9 所用版本。致谢与许可证详情保留在 [Third-party notices](THIRD_PARTY_NOTICES.md) 中。
