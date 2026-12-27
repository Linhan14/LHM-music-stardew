# LHM Music 提交与发布规范

| 发布目标 | 固定位置与名称 |
| --- | --- |
| GitHub 公开仓库 | [Linhan14/LHM-music-stardew](https://github.com/Linhan14/LHM-music-stardew)，主分支 `main` |
| GitHub 正式版 | [Releases](https://github.com/Linhan14/LHM-music-stardew/releases)，标签 `vX.Y.Z`，标题 `LHM Music vX.Y.Z · 更新主题` |
| Nexus Mods（N 网） | [Stardew Valley · 56130](https://www.nexusmods.com/stardewvalley/mods/56130)，页面名固定为 **LHM Music** |
| 玩家安装包 | `dist/LHM-music-X.Y.Z.zip`，解压后只有一个顶层目录 `FloatingLyrics/` |

按本次要求选择操作范围。**提交源码或文档**只更新指定分支。**发布 GitHub 版本**包含源码、版本标签、Release 说明和安装包。**更新 N 网**在现有页面更新文件和文案。两个平台同时发布时共用一份验收过的 ZIP 和 SHA-256，各自核对上一版。

只提交改动时执行第 2 节。发布 GitHub 正式版按第 1–4 节执行。单独更新 N 网时按第 1、3、5 节执行。最后按第 6 节核对实际更新的项目。

## 1. 核对版本与变更

正式版发布后，第一次改动 Mod 功能或修复问题时，先按下列规则确定下一版本，再构建安装包。在更新记录顶部新建 `## X.Y.Z（未发布）`，同一版本的后续改动归入该节。准备正式发布时移除「未发布」标记。保留已发布版本的记录和同名安装包。

1. 从 [项目文件](FloatingLyrics/FloatingLyrics.csproj) 的 `Version` 读取 `X.Y.Z`。沿用指定的版本号。需要定新版本时，兼容性修复递增修订号，新增兼容功能递增次版本号，破坏兼容性的变更递增主版本号。纯文档修改使用 `docs:` 提交，保留应用版本和已有标签。
2. 核对 [README](README.md) 的版本、安装包名和操作说明，在 [CHANGELOG](CHANGELOG.md) 顶部按版本记录实际变化。[源码清单](FloatingLyrics/manifest.json) 保留 `%ProjectVersion%` 占位符。包内版本、ZIP 文件名与 N 网版本字段使用 `X.Y.Z`，Git 标签和 Release 标题使用 `vX.Y.Z`。
3. 分别查看 GitHub 最新正式版和 [N 网主文件](https://www.nexusmods.com/stardewvalley/mods/56130?tab=files)。从各平台上一版之后的记录整理更新说明，跨版时合并中间版本的玩家可见变化。例如从 `0.10.2` 升至 `1.0.4`，应同时说明扫码重试与登录改进、网页登录窗恢复、音量与静音控制、播放器和电影模式改键。只有一个平台需要更新时，以该平台的在架版本为准。

## 2. 提交到 GitHub

### 确认推送目标

**本地工程的 `origin` 曾指向 `Linhan14/LHM-music`。** 每次发布前核对推送地址，公开发布目标是 `Linhan14/LHM-music-stardew`。先在开发目录查看工作区，包括尚未跟踪的源码与许可证。

```powershell
git status --short --branch --untracked-files=all
git remote get-url --push --all origin
git diff --stat
git diff --cached --stat
```

如果远端或提交历史不同，在独立目录从公开仓库的 `main` 建立发布副本。保留开发目录的分支、远端和未提交改动。下面的示例以 `public` 为公开仓库的远端名，已有对应副本时可直接复用。

```powershell
git clone --origin public --branch main https://github.com/Linhan14/LHM-music-stardew.git ..\LHM-music-stardew-publish
if ($LASTEXITCODE -ne 0) { throw '克隆公开仓库失败' }
Set-Location -LiteralPath '..\LHM-music-stardew-publish' -ErrorAction Stop
```

复用已有副本时先切换到它的根目录。以下命令均在公开仓库副本运行。先检查拉取和推送地址及工作区。

```powershell
git remote get-url public
git remote get-url --push --all public
git status --short --branch
```

确认所有地址都指向 `Linhan14/LHM-music-stardew` 且工作区干净后，获取最新分支和标签。按本次主题替换示例分支名。

```powershell
git fetch public --tags
if ($LASTEXITCODE -ne 0) { throw '获取公开仓库更新失败' }
git log -3 --oneline public/main
git switch --no-track -c codex/release-guide public/main
if ($LASTEXITCODE -ne 0) { throw '创建工作分支失败' }
```

### 选择文件并提交

- 将本次变更与公开分支逐项比较，移入所需文件，核对新增、重命名和删除。保留远端独有的有效改动。若两个仓库历史独立，基于公开分支提交审核过的差异，避免整库覆盖或强制推送。
- 源码提交包括相关 `.cs`、项目文件、清单、双语文案、许可证和说明。排除 `bin/`、`obj/`、`dist/`、游戏目录、个人配置、账号会话、密钥、二维码、日志和缓存。安装包作为 Release 附件上传。
- 每次提交围绕一个目的。新增功能用 `feat:`，修复用 `fix:`，文档用 `docs:`，测试用 `test:`。暂存后检查完整差异及文件名。纯文档提交只选相关段落，避免带入尚未发布的版本信息。

以下以提交发布规范为例。核对暂存内容后再执行提交和推送。

```powershell
git add -- RELEASING.md AGENTS.md
git add -p -- README.md
git diff --cached --check
git diff --cached --name-status
git diff --cached
```

```powershell
git commit -m "docs: document GitHub and Nexus Mods releases"
if ($LASTEXITCODE -ne 0) { throw '提交失败' }
git push -u public HEAD
if ($LASTEXITCODE -ne 0) { throw '推送工作分支失败' }
git rev-parse HEAD
git ls-remote --heads public "refs/heads/$(git branch --show-current)"
```

最后两行的提交号应相同。正式发版时，按仓库流程把已验收的改动合入 `main`，再从远端获取合并后的提交。若远端有新改动，先比较并整合，重新验证受影响部分。

## 3. 构建和验包

正式发布从公开仓库已确认的提交构建。仅更新 N 网时，可直接复用目标版本已核验的本地 ZIP 或 GitHub Release 附件。已有发布包时先比对版本和哈希，避免重复打包。

需要构建时，在公开仓库副本中确认工作区干净，核对 `public/main` 最新提交是否为目标版本。按 [构建说明](README.md#从源码构建) 设置游戏路径，构建成功后记录提交号、包名与 SHA-256。

```powershell
git fetch public --tags
if ($LASTEXITCODE -ne 0) { throw '获取发布提交失败' }
git status --short --branch
git log -1 --format='%H %s' public/main
```

确认上述提交后，在发布副本检出该提交并构建。

```powershell
git switch --detach public/main
if ($LASTEXITCODE -ne 0) { throw '检出发布提交失败' }
$commit = git rev-parse HEAD
[xml]$project = Get-Content -LiteralPath '.\FloatingLyrics\FloatingLyrics.csproj' -Raw -Encoding UTF8
$version = [string]$project.Project.PropertyGroup.Version
$tag = "v$version"
$zip = ".\dist\LHM-music-$version.zip"
dotnet build .\FloatingLyrics\FloatingLyrics.csproj -c Release -p:EnableModZip=true -p:EnableModDeploy=false
if ($LASTEXITCODE -ne 0) { throw '构建失败' }
Get-FileHash -Algorithm SHA256 -LiteralPath $zip
```

- 检查 `FloatingLyrics/manifest.json` 的 `Name` 为 `LHM Music`、`UniqueID` 为 `LHM.FloatingLyrics`、`EntryDll` 为 `FloatingLyrics.dll`、`Version` 与项目一致。保留现有目录名和标识，便于覆盖升级。
- 检查主 DLL、依赖、`i18n/default.json`、`i18n/zh.json`、`assets/webview2/WebView2Loader.dll` 和 `licenses/`。排除个人文件、嵌套压缩包和额外目录层级。
- 按改动范围验证安装和升级、双平台登录与选歌、队列和音量、跳转与歌词同步、四季消散、电影模式进出与 HUD 恢复。涉及快捷键时测试改键、冲突提示、重启后保留设置和恢复默认 F8、F9。记录实际测试环境和结果，区分构建检查、离线验证和游戏内实测。

## 4. 发布 GitHub Release

在上一步的 PowerShell 会话中，确认 `$commit` 是验收过的提交。先查远端同名标签。新版本使用带说明的标签，只推送本次标签。

```powershell
git ls-remote --tags public "refs/tags/$tag" "refs/tags/$tag^{}"
if ($LASTEXITCODE -ne 0) { throw '查询远端标签失败' }
```

查询成功且没有同名标签时执行以下命令。若标签已存在，先核对它指向的提交和已有 Release。同一提交可继续补齐未完成的发布。已发布的标签和安装包保留原样，修改二进制内容时使用新版本。

```powershell
git tag -a $tag $commit -m "LHM Music $tag"
if ($LASTEXITCODE -ne 0) { throw '创建标签失败' }
git push public "refs/tags/$tag"
if ($LASTEXITCODE -ne 0) { throw '推送标签失败' }
git ls-remote --tags public "refs/tags/$tag^{}"
```

1. 核对最后一行返回的提交号与 `$commit` 一致。在 [GitHub Releases](https://github.com/Linhan14/LHM-music-stardew/releases) 新建草稿，选择刚推送的标签。
2. 标题使用 `LHM Music vX.Y.Z · 更新主题`。正文沿用「更新内容」「安装与升级」两节，写清玩家能感知的变化、操作入口、兼容要求、升级时如何保留配置及实际验证范围。
3. 上传 `LHM-music-X.Y.Z.zip` 到附件区。GitHub 自动生成的源码归档供开发者使用，安装说明应指向 Mod ZIP。检查草稿后发布，正式稳定版核对 Latest 标记。[GitHub 发布说明](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository)

## 5. 更新 Nexus Mods

在已登录的作者账号下打开 [LHM Music · 56130](https://www.nexusmods.com/stardewvalley/mods/56130)。确认游戏为 Stardew Valley、页面编号及编辑权限，沿用现有页面和下载历史。

| 项目 | 更新方式 |
| --- | --- |
| 页面名称与版本 | 名称固定为 `LHM Music`。页面版本及新文件版本统一为 `X.Y.Z`。 |
| 主文件 | 在文件管理中更新现有主文件，上传验收过的同一份 ZIP。文件显示名用 `LHM Music`，归入 `Main Files`，有主下载选项时将新版设为默认。 |
| 文件描述 | 用一两句话概括本次更新，注明适用平台、安装目录和升级时保留 `config.json`。 |
| 简介与完整描述 | 沿用页面已有语言和排版。根据功能变化同步平台登录、播放操作、歌词设置、电影模式及快捷键。保留有效的图片、链接、署名和权限说明。 |
| 前置依赖 | 按清单核对 Windows x64、星露谷 1.6 和兼容的 SMAPI。说明 WebView2 供网易云网页登录使用。 |
| 更新日志 | 在 Changelog 中按版本补齐玩家可见的变更。已存在同版本记录时编辑该条，避免重复。 |

保存文件信息、页面说明和更新日志。等待上传处理和扫描完成，确认新版可下载后，再检查旧主文件是否已转入旧版本区。若仍列为主文件，将其移入 `Old Files` 或使用站点提供的归档功能，保留历史文件。扫描待处理时记录状态，避免重复上传。参考 [Nexus Mods 作者指南](https://help.nexusmods.com/article/136-best-practices-for-mod-authors) 和 [文件扫描说明](https://help.nexusmods.com/article/117-file-scan-statuses)。

## 6. 发布后核对

从玩家可见的页面重新检查本次更新的目标。GitHub 核对分支提交、标签、Release 正文与附件，N 网核对页面标题、版本、主文件、旧文件和更新日志。下载可用的安装包，对比 SHA-256。站点重命名时按文件内容核对。

交付时列出本次版本、提交号和标签、各平台实际链接、安装包哈希及验证结果。某个平台只保存了草稿、正在扫描或发布失败时，单独标明进度，续发前先查已有标签、附件和文件记录。
