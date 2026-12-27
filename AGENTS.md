# LHM Music 工程入口

先读 [README.md](README.md) 了解现行功能、默认配置和构建方式。[CHANGELOG.md](CHANGELOG.md) 按版本记录已实现的改动。

提交或发布前，按 [GitHub 和 N 网提交与发布规范](RELEASING.md) 核对目标。公开仓库为 `Linhan14/LHM-music-stardew`，N 网沿用 Stardew Valley 的 `56130` 页面。先检查实际推送地址，避免将本地 `origin` 误作公开仓库。

以当前工作区的 `FloatingLyrics/` 为准。接手时用 `git status --short --untracked-files=all` 和 `rg --files FloatingLyrics` 核对文件，包含尚未提交的源码。当前版本取自 [项目文件](FloatingLyrics/FloatingLyrics.csproj) 的 `Version`，Mod 标识和入口见 [清单](FloatingLyrics/manifest.json)。`bin/`、`obj/` 和 `dist/` 是构建输出。

## 源码定位

以下路径均相对于 `FloatingLyrics/`。

| 功能 | 入口与职责 |
| --- | --- |
| SMAPI 与配置 | `ModEntry.cs` 注册输入、更新和绘制事件，管理电影模式和设置保存。`ModConfig.cs` 定义默认值和取值范围。 |
| 播放器界面 | `PlayerMenu.cs` 处理输入、搜索和歌单。`PlayerMenu.Chrome.cs` 负责布局和主题。`PlayerMenu.Provider.cs`、`PlayerMenu.Account.cs`、`PlayerMenu.Playback.cs`、`PlayerMenu.Style.cs`、`PlayerMenu.Particles.cs` 分别处理平台、账号、播放栏与队列、歌词样式和消散效果。 |
| 积木界面 | `PlayerMenu.Maple.cs`、`PlayerMenu.Scan.cs` 和 `PlayerMenu.Garden*.cs` 负责红枫、扫码框和花园播放器。`MapleArt.cs` 与 `GardenArt.cs` 读取 `Art/` 中的内嵌资源，`MapleBackdrop.cs` 处理背景虚化。 |
| 平台接入 | `MusicServices.cs` 定义账号和曲库接口。`Netease*.cs`、`QqMusic*.cs` 与 `KuGouLite*.cs` 各自实现登录、请求、搜索、歌单、歌词和音源获取。`MusicBrowserLogin.cs` 负责网易云网页登录窗口。`MusicSessionFile.cs` 保存和读取加密会话。 |
| 播放与音量 | `MusicPlayback.cs` 管理加载、播放状态、跳转和歌词同步。`PlaybackQueue.cs` 管理播放顺序。`MusicAudio.cs` 在内存中接收音频，用 Windows Media Foundation 解码，通过 NAudio 调节歌曲音量并输出。 |
| 歌词与文本 | `LrcTimeline.cs` 解析时间戳并拆分长句。`LyricTransition.cs` 管理换句和消散时序。`LyricRenderer.cs` 绘制浮动歌词、四季粒子和电影字幕。`GameText.cs`、`TextRasterizer.cs` 负责字体与文字绘制。 |
| 本地化与许可 | `i18n/default.json` 和 `i18n/zh.json` 提供英文、中文文案。`licenses/` 和项目文件中的依赖项提供随包许可。 |

## 核对构建结果

按 README 构建 Release。检查压缩包内的 `FloatingLyrics/manifest.json` 与项目版本一致，入口为 `FloatingLyrics.dll`，并确认语言文件、依赖、WebView2 加载器和许可齐全。玩家配置和登录会话保留在本机。

游戏内验收可从三个平台的 F8 登录、搜索和歌单开始。网易云和 QQ 音乐依次检查播放队列、音量与静音、跳转后的歌词同步、辉光与季节消散、F9 进出电影模式和 HUD 恢复。
