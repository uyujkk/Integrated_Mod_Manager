# 软件结构 / Software Structure

本文说明 Integrated Mod Manager 由哪些部分组成、各部分如何协作、数据存放在哪里，以及代码如何构建、测试和发布。适用于 5.2.0（`main`，2026-12-31）。

This document describes how Integrated Mod Manager is put together: its parts, how they work together, where data lives, and how the code is built, tested and released. It reflects 5.2.0 (`main`, 2026-12-31).

相关文档 / Related: [测试与构建 / Testing](./TESTING.md) · [组合包格式 / Combination bundles](./Combination-Bundles.md) · [界面外观 / UI design](./UI-Fluent-Design-Plan.md) · [用户手册 / User guide](../guides/zh-CN/用户手册.md) · [许可证 / Licensing](../LICENSING.md)

图中的标签只用英文和代码里的名字，说明放在图的上方。The diagram labels use English and code names only; each diagram is explained above it.

## 目录 / Contents

1. [技术栈 / Technology](#1-技术栈--technology)
2. [仓库目录 / Repository layout](#2-仓库目录--repository-layout)
3. [项目与依赖 / Projects and dependencies](#3-项目与依赖--projects-and-dependencies)
4. [运行时结构 / Runtime layout](#4-运行时结构--runtime-layout)
5. [主程序内部 / Inside the application](#5-主程序内部--inside-the-application)
6. [Core 模块 / Core modules](#6-core-模块--core-modules)
7. [数据与状态 / Data and state](#7-数据与状态--data-and-state)
8. [关键流程 / Key flows](#8-关键流程--key-flows)
9. [构建、测试与发布 / Build, test and release](#9-构建测试与发布--build-test-and-release)
10. [约定 / Conventions](#10-约定--conventions)
11. [许可证边界 / Licensing boundary](#11-许可证边界--licensing-boundary)

## 1. 技术栈 / Technology

| 部分 / Part | 技术 / Technology |
| --- | --- |
| 主程序 / Application | C# 12、.NET 8、WinUI 3（Windows App SDK 1.7，自包含 / self-contained），`net8.0-windows10.0.19041.0`；CommunityToolkit.Mvvm 与 WinUI 设置控件 / settings controls；WebView2（在线页里的 GameBanana 网页 / the GameBanana page in Online） |
| 核心库与数据 / Core and data | .NET 8 类库 / class libraries；SQLite（`Microsoft.Data.Sqlite` 8.0） |
| 启动器 / Launcher | .NET Framework 4.x，由 `csc.exe` 编译的单文件程序 / a single-file program compiled with `csc.exe` |
| 更新器 / Updater | .NET 8，依赖框架的单文件程序（`dotnet publish`），只需要主程序同样需要的 .NET 8 运行时 / a framework-dependent .NET 8 single file needing only the runtime the app needs |
| 测试 / Tests | xUnit、coverlet 覆盖率 / coverage、Roslyn（文案检查 / UI text checks）、FlaUI（界面自动化 / UI automation） |
| 构建与 CI / Build and CI | MSBuild、PowerShell 脚本 / scripts、GitHub Actions（`windows-latest`）、CodeQL、Dependabot |

`Directory.Build.props` 统一设置 `LangVersion=12`、可空引用和隐式 using；`.editorconfig` 的规则由 `scripts/check-code-style.ps1` 在 CI 中检查。
`Directory.Build.props` pins `LangVersion=12`, nullable references and implicit usings for every project; `scripts/check-code-style.ps1` enforces `.editorconfig` in CI.

## 2. 仓库目录 / Repository layout

```text
src/
  IntegratedModManager.Core/              界面无关的逻辑 / UI-free logic
  IntegratedModManager.Data/              SQLite 缓存与索引 / SQLite caches and index
  IntegratedModManager.EndfieldLaunch/    内置终末地启动（AGPL-3.0-only）/ integrated Endfield launch
  IntegratedModManager.UpdateAgent.Core/  把更新器编译成可测试的程序集 / updater as a testable assembly
  Launcher/                               WinUILauncher.cs；LocalUpdateAgent.cs、.csproj（更新器 / updater）
  WinUI3/                                 主程序 ModFolderCopier.WinUI / the WinUI application
tests/
  Core.Tests/  DataStore.Tests/  UpdateAgent.Tests/  EndfieldLaunch.Tests/   单元测试 / unit tests
  Online.Tests/                           真实网站检查（每日 CI）/ live-site checks, daily in CI
  UI.Tests/                               界面自动化（FlaUI，CI 中运行）/ UI automation, run in CI
  Performance/                            性能基准 / benchmarks
  TestData/                               合成测试数据与在线样例 / synthetic fixtures and online samples
tools/
  DeveloperTools/                         开发者工具，从 4.8.3 起随发布单独提供 / Developer Tools, a separate release asset from 4.8.3
  online-fixtures/                        生成在线样例 / generates the online samples
  ui-baseline/                            截图基线脚本 / screenshot baseline script
scripts/                                  构建、测试、打包与测试夹具脚本 / build, test, packaging and fixture scripts
docs/                                     手册、发布说明、验证记录、开发文档 / manuals, releases, verification, development
.github/                                  工作流、Issue/PR 模板、贡献与安全说明 / workflows, templates, contributing, security
```

打开 [`IntegratedModManager.sln`](../../IntegratedModManager.sln) 可一次加载全部项目。Open the solution to load every project.

## 3. 项目与依赖 / Projects and dependencies

### 3.1 发布的项目 / Shipped projects

图：箭头表示“引用”。主程序引用 Core、Data 和 EndfieldLaunch；Data 引用 Core。启动器和更新器各自是独立的可执行文件，不引用其他项目。
Diagram: an arrow means "references". The app references Core, Data and EndfieldLaunch; Data references Core. The launcher and the updater are separate executables with no project references.

```mermaid
flowchart TB
  subgraph exe["Executables"]
    direction LR
    L["Launcher<br/>IntegratedModManager.exe"]
    App["WinUI3<br/>ModFolderCopier.WinUI.exe"]
    Upd["Updater<br/>LocalUpdateAgent.exe"]
  end
  subgraph lib["Libraries"]
    direction LR
    EL["EndfieldLaunch<br/>AGPL-3.0"]
    Data["Data<br/>SQLite"]
    Core["Core"]
  end
  App --> EL
  App --> Data
  App --> Core
  Data --> Core
```

| 项目 / Project | 职责 / Responsibility |
| --- | --- |
| `IntegratedModManager.Core` | 不依赖控件的全部业务逻辑：解压、部署、预设、在线数据、快捷键、更新、布局策略等，几乎全部有单元测试。All business logic that needs no controls; nearly all of it is unit tested. |
| `IntegratedModManager.Data` | `AppDataStore` 管理 SQLite 数据库；在线元数据缓存与仓库索引的适配器。SQLite store plus adapters for online metadata and the repository index. |
| `IntegratedModManager.EndfieldLaunch` | 以官方签名的 `Games.exe` 为父进程启动终末地、与 XXMI/EFMI 集成、保存启动设置与恢复点。唯一的 AGPL 组件。Launches Endfield under the signed `Games.exe`, integrates with XXMI/EFMI, stores launch settings and restore points. The only AGPL component. |
| `Launcher/WinUILauncher.cs` | 启动器：找到并启动 `WinUI3/ModFolderCopier.WinUI.exe`；找不到程序文件或 Windows 拦截启动时，用中文或英文说明怎么处理。The launcher: finds and starts the app, and explains in Chinese or English what to do when the program file is missing or Windows blocks the start. |
| `Launcher/LocalUpdateAgent.csproj` | 把更新器发布成单个 `LocalUpdateAgent.exe`（.NET 8，不再被机器学习扫描引擎误报）。Publishes the updater as one `LocalUpdateAgent.exe` on .NET 8. |
| `IntegratedModManager.UpdateAgent.Core` | 不含自己的源码，只把 `src/Launcher/LocalUpdateAgent.cs` 编译成程序集供测试使用。Has no sources of its own; compiles the updater source for tests. |
| `tools/DeveloperTools` | 开发者工具：独立的 WinUI 3 程序，引用 Core，版本与主程序相同，作为单独的附件发布，解压到安装目录的 `DeveloperTools` 文件夹（`DeveloperToolsLocation`）。只读查看主程序的数据：状态记录（`StateRecordAudit`）、日志（`LogReader`）、缓存（`CacheInventory`）、Mod 按键、翻译（`LanguageFileComparer`）、诊断（`DiagnosticSummary`），逻辑都在 Core 的 `DeveloperTools` 目录并有测试。The Developer Tools: a standalone WinUI 3 app on Core with the app's version, released as a separate asset that unpacks into the install's `DeveloperTools` folder; read-only views of the app's data, with their logic in Core's `DeveloperTools` folder and tested there. |
| `WinUI3` | 主程序：窗口、八个页面、服务层、置顶浮窗、按键发送、本地化文案。The application: window, eight pages, services, overlay, key input, localized text. |

### 3.2 测试与工具 / Tests and tools

图：每个测试项目指向它测试的项目。`UI.Tests` 不引用项目，而是启动构建好的程序；`UpdateAgent.Core` 编译更新器的源文件。
Diagram: each test project points at what it tests. `UI.Tests` references no project; it starts the built app. `UpdateAgent.Core` compiles the updater's source file.

```mermaid
flowchart LR
  subgraph tests["tests/ and tools/"]
    direction TB
    CT["Core.Tests"]
    OT["Online.Tests"]
    DT["DataStore.Tests"]
    ET["EndfieldLaunch.Tests"]
    UT["UpdateAgent.Tests"]
    PF["Performance"]
    UI["UI.Tests"]
    DevT["DeveloperTools"]
  end
  subgraph src["src/"]
    direction TB
    Core["Core"]
    Data["Data"]
    EL["EndfieldLaunch"]
    UAC["UpdateAgent.Core"]
    App["WinUI3 app"]
    Upd["LocalUpdateAgent.cs"]
  end
  CT --> Core
  OT --> Core
  DevT --> Core
  DT --> Data
  PF --> Data
  ET --> EL
  UT --> UAC
  UAC -. "compiles" .-> Upd
  UI -. "starts" .-> App
```

`Core.Tests` 还把主程序里几个不依赖控件的文件（如 `BetaShellConfig`、`ShortcutPageViewModel`、`SettingsViewModel`、在线状态适配器）一起编译来测试；公共依赖在 `tests/TestDependencies.props`。
`Core.Tests` also compiles a few control-free files of the app (such as `BetaShellConfig`, `ShortcutPageViewModel`, `SettingsViewModel` and the online state adapters); shared test dependencies are in `tests/TestDependencies.props`.

## 4. 运行时结构 / Runtime layout

### 4.1 安装包 / Package

```text
IntegratedModManager.exe        启动器（.NET Framework）/ launcher
ModFolderCopier.exe             兼容入口（v3.8.5 起的原位更新）/ compatibility entry for in-place updates from v3.8.5
LocalUpdateAgent.exe            更新器（.NET 8 单文件）/ updater (.NET 8 single file)
LICENSE, LICENSE-AGPL-3.0.txt, LICENSING.md, README.md, 开始使用.md, PACKAGE-INFO.json, 验证状态.md
docs/                           手册、发布说明、截图、验证记录 / manuals, release notes, screenshots, verification
WinUI3/
  ModFolderCopier.WinUI.exe     主程序 / the application
  *.dll                         .NET、Windows App SDK、项目库 / runtime, Windows App SDK, project libraries
  Tools/                        7-Zip（7z.exe、7z.dll、许可证 / license）
  licenses/                     MIT、AGPL、NOTICE、LICENSING
  config.ini, beta-shell.json, cache/, backups/, snapshots/, diagnostics/   用户数据（运行后生成）/ user data, created at run time
```

安装包目录结构在多个版本间保持不变，旧版本的更新器依赖它。`scripts/release-file-policy.ps1` 规定哪些文件进入安装包，并排除用户数据。
The package layout stays the same across releases because older updaters depend on it. `scripts/release-file-policy.ps1` decides which files ship and excludes user data.

### 4.2 进程 / Processes

图：用户启动启动器，启动器启动主程序。主程序在需要时启动其他进程：解压用 7-Zip，在线页里的 GameBanana 网页由 WebView2 运行，确认更新后启动更新器，终末地由启动组件经 `Games.exe` 启动。5.1 起还有三种：插件是单独的程序，由它再调用 Endfield Studio 的命令行和 Blender；EFF Mod 的完整检查在带 `--eff-check` 的本程序进程里加载 EFF 作者的检查 DLL，出错也不影响窗口；AI 工具用 `--ai-tools` 启动本程序，它没有窗口，把每个调用经命名管道交给正在运行的管理器。按键用 `SendInput` 发给选中的游戏窗口；浮窗的角色识别从游戏窗口截取框选区域（优先 DXGI Desktop Duplication），文字识别用 Windows 自带的 OCR，这两样都在主程序进程里，不启动其他进程、不联网。
Diagram: the user starts the launcher, which starts the app. The app starts other processes when needed: 7-Zip for archives, WebView2 for the GameBanana page in Online, the updater after an update is confirmed, and Endfield through `Games.exe`. Since 5.1 there are three more: a plugin is a program of its own, which in turn calls Endfield Studio's command line and Blender; the full check of EFF Mods loads the EFF author's DLL in a process of this program started with `--eff-check`, so a fault there leaves the window alone; and an AI program starts this one with `--ai-tools`, which has no window and hands every call to the running manager through a named pipe. Keys go to the chosen game window with `SendInput`; the overlay's character recognition captures a region of the game window (DXGI Desktop Duplication first) and reads text with Windows' own OCR, both inside the app's process and without the network.

```mermaid
flowchart TB
  U(["User"]) --> L["Launcher"]
  L --> App["WinUI3 app"]
  App -->|"archives"| Z["7z.exe"]
  App -->|"likes page"| WV["WebView2"]
  App -->|"update"| Upd["Updater"]
  Upd -->|"restart"| L
  App -->|"Endfield"| G["Games.exe"]
  App -->|"convert"| PG["Plugin program"]
  PG -->|"runs"| ES["Endfield Studio CLI<br/>Blender"]
  App -->|"--eff-check"| EC["Check process<br/>EFF's DLL"]
  AI["AI program"] -->|"MCP over stdio"| AT["App as<br/>--ai-tools"]
  AT -->|"named pipe"| App
  App -.->|"SendInput"| W["Game window"]
  W -.->|"region capture<br/>DXGI or screen DC"| App
```

- `Program.cs` 替换了 XAML 生成的入口：先处理没有窗口的命令（终末地启动 `--endfield-game-only --from-xxmi`、`--eff-check`、`--ai-tools`，都不占用单实例），再检查单实例；同一目录的第二次启动会激活已有窗口后退出。之后才看“以管理员身份启动”（Core 的 `StartupElevation`）：需要时请求授权并重新启动自己，用户拒绝就照常打开。
  `Program.cs` replaces the XAML entry point: it handles the commands without a window first (the Endfield launch, `--eff-check` and `--ai-tools`, none of which takes the single-instance key), then enforces one instance per install folder; a second start activates the existing window and exits. Only then comes **Start as administrator** (Core `StartupElevation`): when chosen and needed, it asks Windows and starts itself again; if the user declines, the app opens as usual.
- `--restart-after <pid>` 让以管理员身份重启的新进程等待旧进程退出（终末地需要管理员权限才能接收按键）。
  `--restart-after <pid>` makes an elevated restart wait for the previous process (Endfield only accepts keys from an elevated sender).
- WebView2 使用自己的配置文件夹 `WinUI3/cache/gamebanana-webview2`，和用户的浏览器分开；设置页可以删除它。
  WebView2 uses its own profile folder, `WinUI3/cache/gamebanana-webview2`, separate from the user's browser; Settings can delete it.

## 5. 主程序内部 / Inside the application

### 5.1 窗口与页面 / Window and pages

图：`MainWindow` 是外壳：标题栏（带搜索框）、`NavigationView` 和页面宿主 `PageContentHost`。八个页面由宿主显示，全局消息用底部的 `InfoBar`，对话框都经 `DialogService` 显示，置顶浮窗是单独的窗口。
Diagram: `MainWindow` is the shell: a title bar with search, a `NavigationView` and the page host `PageContentHost`. The host shows the eight pages; app-wide messages use the `InfoBar` at the bottom; every dialog goes through `DialogService`; the overlay is a window of its own.

```mermaid
flowchart LR
  MW["MainWindow"]
  MW --> TB["TitleBar<br/>search, Ctrl+K"]
  MW --> NV["NavigationView"]
  MW --> IB["AppInfoBar"]
  NV --> Host["PageContentHost"]
  Host --> P1["Dashboard"]
  Host --> P2["Workspace"]
  Host --> P3["Online"]
  Host --> P4["Updates"]
  Host --> P5["Shortcuts"]
  Host --> P6["Settings"]
  Host --> P7["Plugins"]
  Host --> P8["Convert"]
  MW --> DS["DialogService"]
  MW --> OW["Overlay window"]
```

| 页面 / Page | 文件 / Files | 创建时机 / Created |
| --- | --- | --- |
| 仪表盘 / Dashboard | `Pages/DashboardPage.xaml(.cs)` | 第一次显示 / first shown |
| Mod 工作区 / Workspace | `Pages/WorkspacePage.xaml(.cs)`、`Pages/Workspace/*` | 第一次显示 / first shown（扫描、状态行和路径操作不需要它 / the scan, status line and path actions run without it） |
| 在线 / Online | `Pages/OnlinePage.xaml(.cs)`、`Pages/Online/*` | 第一次显示 / first shown（下载不需要它 / downloads run without it） |
| 更新 / Updates | `Pages/UpdatesPage.xaml(.cs)` | 第一次显示 / first shown |
| 快捷键 / Shortcuts | `Pages/ShortcutsPage.xaml(.cs)` | 第一次显示 / first shown |
| 设置 / Settings | `Pages/SettingsPage.xaml(.cs)` | 第一次显示 / first shown |
| 插件 / Plugins | `Pages/PluginsPage.xaml(.cs)` | 第一次显示 / first shown |
| 转换 / Convert | `Pages/ConvertPage.xaml(.cs)` | 第一次显示；导航项只在当前仓库是终末地、有 EFMI 仓库并且装了转换插件时出现。转换由 `PluginService` 进行，离开页面照常继续 / first shown; its entry is there only for an Endfield repository, with an EFMI one and the converter installed. `PluginService` does the work, which goes on whatever page is shown |

**页面宿主 / Page hosting.** 页面第一次显示时加入 `PageContentHost`，之后一直留在窗口里；切换只改哪一页可见（`MainWindow.Shell.cs` 的 `ShowPage`），所以滚动位置、选中项和进行中的加载都保留。4.8.1 及以前每次切换都把页面移出再放回，整页重新加载和排版（#135）。唯一的例外：仪表盘的入门提示（`TeachingTip`）打开时，页面只是折叠的话提示不会关，所以这时仪表盘仍从宿主移出。
A page joins `PageContentHost` the first time it is shown and then stays; a switch only changes which page is visible (`ShowPage` in `MainWindow.Shell.cs`), so scroll positions, selections and loading work are kept. Up to 4.8.1 every switch took the page out and put it back, reloading and laying out all of it (#135). The one exception: a collapsed page does not close the Dashboard's getting-started `TeachingTip`, so while it is open the Dashboard still leaves the host.

图：一个页面在宿主里的状态。
Diagram: the states of a page in the host.

```mermaid
stateDiagram-v2
  [*] --> NotCreated
  NotCreated --> Shown: first visit
  Shown --> Hidden: other page
  Hidden --> Shown: visit again
  Shown --> Removed: Dashboard with tip open
  Removed --> Shown: visit again
```

页面里依赖“是否在屏幕上”的逻辑看 `IsLoaded && Visibility == Visible`，而不是只看 `IsLoaded`（仪表盘的提示和路径展开、快捷键页的按键渲染）。
Code that depends on "is the page on screen" checks `IsLoaded && Visibility == Visible`, not `IsLoaded` alone (the Dashboard's tip and paths, the Shortcuts page's bindings).

### 5.2 服务与页面接口 / Services and page interfaces

图：页面通过 `AppServices` 共享状态和服务，只在需要窗口的地方通过接口回调窗口。在线页和工作区页的接口由窗口实现（`MainWindow.OnlineHost.cs`、`MainWindow.WorkspaceHost.cs`）；浮窗通过 `IShortcutOverlayActions` 请求 `ShortcutPanelService` 做事，窗口和页面通过 `IShortcutOverlay` 控制浮窗。
Diagram: pages share state and services through `AppServices` and call back into the window only through interfaces. The window implements the Online and Workspace interfaces (`MainWindow.OnlineHost.cs`, `MainWindow.WorkspaceHost.cs`); the overlay asks `ShortcutPanelService` through `IShortcutOverlayActions`, and the window and pages drive the overlay through `IShortcutOverlay`.

```mermaid
flowchart LR
  Pages["Eight pages"]
  MW["MainWindow"]
  AS["AppServices<br/>services and<br/>view models"]
  OC["Overlay<br/>controller"]
  Pages -->|"use"| AS
  MW -->|"owns"| AS
  OC -->|"reads"| AS
  Pages -.->|"IOnlineHost<br/>IWorkspaceHost"| MW
  OC -.->|"IShortcutOverlay-<br/>Actions"| AS
  MW -.->|"IShortcutOverlay"| OC
```

| 服务 / Service（`Services/`） | 作用 / Role |
| --- | --- |
| `AppServices` | 窗口创建一次，所有页面共用：下面的服务和共享的 ViewModel（设置、更新、仪表盘、路径、快捷键）。Created once by the window and shared by every page. |
| `LanguageService`、`AppearanceService` | 界面语言与 `T()`/`M()` 文案查找；主题和密度，变化时通知页面。UI language and text lookup; theme and density, announced to pages. |
| `ShellConfigService` | `beta-shell.json` 和 `config.ini` 的位置、读写与备份。Where the two settings files live and how they are read, written and backed up. |
| `ConfigurationService`、`ShellSettings` | 加载和保存两个设置文件：仓库、外壳自己的设置（`ShellSettings`：当前页面、更新检查与最近一次发布、备份上限、动画、主题、托盘、标题栏搜索、导航、密度、冲突检测、窗口位置、新功能、入门提示）和各服务保存的状态；`config.ini` 的路径、语言、快捷键说明、Mod 链接和追踪来源。Loading and saving both settings files: repositories, the shell's own settings (`ShellSettings`) and every service's saved state; config.ini's paths, language, shortcut notes, Mod links and tracked origins. |
| `RepositoryService` | 已配置的仓库和当前仓库。The configured repositories and the current one. |
| `DialogService` | 显示所有对话框：设置 `XamlRoot`、主题和默认样式，同一时间只开一个。Shows every dialog: XamlRoot, theme, default style, one at a time. |
| `StatusService` | 全局通知，由窗口显示在 `InfoBar`。App-wide notifications shown in the InfoBar. |
| `DeploymentService`、`DownloadService`、`LaunchService` | 部署备份位置；下载任务（新建、进度、清除）及其记录；启动加载器或启动器。Deployment backups; download tasks (creating, progress, clearing) and their record; starting the loader or launcher. |
| `OnlineDownloadService` | 在线 Mod 的下载和安装：刷新文件、选择位置、重复检查、下载、解压、安装记录、重试，以及给没有预览图的 Mod 保存最多 8 张 GameBanana 展示图（安装后自动，或工作区里手动）；没有在线页也能运行，在线页存在时显示进度（`IOnlineDownloadView`）。Downloading and installing online Mods, and saving up to 8 GameBanana screenshots into a Mod without a preview (after an install, or by hand from the workspace), with or without the Online page; the page shows progress while it exists. `OnlineDownloadService.Conversion.cs`：下载 EFMI Mod 后交给转换插件，相同文件已下载时直接转换。`OnlineDownloadService.Conversion.cs` hands a downloaded EFMI Mod to the converter plugin, and one that was downloaded before without another download. |
| `EffService` | 5.1 起，终末地的两种加载方式：EFMI 和 EFF 各有自己的仓库，这个服务判断哪个是哪个，安装和更新 EFF（Core `EffInstaller`，只在用户点击时），开关链接方式，并让一方给另一方让路：默认启用一方的 Mod 前先停用另一方的，并记下停用了哪些（`PausedMods`），切换回来时一起恢复。`AllowBothEndfieldLoaders` 允许两者同时启用。Endfield's two loaders since 5.1: EFMI and EFF each have a repository of their own. It says which is which, installs and updates EFF on the user's click (Core `EffInstaller`), switches links on and off, and lets one make way for the other: by default enabling a Mod of one first disables the other's and remembers them (`PausedMods`) for switching back; `AllowBothEndfieldLoaders` allows both. |
| `PluginService` | 5.1 起，可选插件：从项目的插件仓库读列表、安装、更新和移除，并让插件逐个处理 Mod（`PluginJob`，一次一个，每个任务也是一个下载任务）。插件是单独的程序，从不加载进本程序；结果先写进 `.imm-import-*` 临时文件夹，完整了才放进目标仓库，而且不启用（5.1.1 起一个来源文件夹可以得到多个 Mod）。游戏运行时转换会等待；插件用 `besideGame` 标明不占用游戏显卡的选项值后不必等待（`PluginAction.RunsBesideGame`）。Optional plugins since 5.1: lists, installs, updates and removes them from the project's plugin repository and lets them work on Mods, one at a time (`PluginJob`, also shown as a download task). A plugin is a program of its own and is never loaded into the app; what it makes is staged in an `.imm-import-*` folder, moved into the target repository only once it is whole, and not enabled. Since 5.1.1 one source folder can give several Mods. A conversion waits while the game runs, unless the chosen options hold a value the plugin marks `besideGame`, with which it leaves the game's graphics card alone (`PluginAction.RunsBesideGame`). 每个结果带有 `.imm-plugin.json`（插件版本和选项，`PluginStamp`）；插件用 `mark` 指明自己产物中的标志文件，用 `renew` 指明早于哪个版本的结果值得重新转换。替换时由 `EffModCarryOver` 沿用 id、开关设置和预览图，再由 `ModUpdateReplacement` 备份并交换。Each result holds `.imm-plugin.json` with the plugin's version and options (`PluginStamp`). A plugin names a file by which its results are told apart (`mark`) and the version before which they gain from another conversion (`renew`). When one is replaced, `EffModCarryOver` takes over the id, the switch settings and the previews, and `ModUpdateReplacement` backs up and swaps. |
| `AiToolsService` | 5.1 起，AI 助手能做的事，默认关闭：读取转换状态和报错、换选项重试、修改转换后 Mod 的开关。Mod 用它在仓库里的位置表示，选项来自插件自己的清单，不接受路径或命令；转换和修改都要用户在窗口里同意，修改前备份。What an AI assistant may do since 5.1, off by default: read the state and errors of conversions, try again with other options, and change a converted Mod's switches. Mods are named by their place in a library and options by the plugin's own list, never a path or a command; converting and changing wait for the user's approval, with a backup first. |
| `OnlineCharacterOptionsService` | 当前仓库的角色列表（内置终末地角色、Wiki 目录、列表里出现的角色）；没有在线页时也随目录加载更新，收藏、工作区头像和分类映射用它。The current repository's character list, kept up to date without the Online page. |
| `SlotService`、`PresetPreviewService` | 状态槽位（各 Mod 的槽位、默认槽位、浮窗里用 F10 热切换、加载器自动保存间隔和着色器缓存）和预设、槽位的图片（保存、截取、清理）。工作区的槽位卡片在工作区页面里，浮窗的图片墙和框选在 `ShortcutPanelService`。State slots (per-Mod slots, Default slots, switching from the overlay with F10, the loader's auto-save interval and shader cache) and pictures of presets and slots; the workspace's slot card is in the workspace page, the overlay's gallery and framing in `ShortcutPanelService`. EFF 仓库的 `state.ini` 由 Core 的 `EffStateEngine` 读写，槽位和预设的界面不变。In an EFF repository Core `EffStateEngine` reads and writes each Mod's `state.ini`; slots and presets look the same. |
| `CombinationService` | 组合预设：所有仓库的预设、当前选中的预设、保存或恢复时的忙碌状态（窗口锁住导航，工作区锁住按钮），以及捕获已启用的组合和加载器参数（工作区和浮窗共用）。预设卡片、组合包和预设分享在工作区页面里，恢复的步骤在 `CombinationRestoreService`。Combination presets: every repository's presets, the selected one, the busy state while one is saved or restored (the window locks its navigation, the workspace its buttons), and capturing the enabled combination with its loader values (shared by the workspace and the overlay). The preset card, bundles and shared presets are in the workspace page; restoring's steps are in `CombinationRestoreService`. |
| `CombinationRestoreService` | 恢复组合预设（OV-25）：从工作区页面拆出，浮窗以后也用它。分为预览（`PrepareAsync`，只读，记下外部文件夹当时的状态）、接管外部文件夹（`TakeOver`，先逐个核对预览）、冲突检查（`FindConflictsAsync`）和执行（`RunAsync`：所有问题之后重新预览，不一致就停止；备份、按备份删除、部署、和预设比对、写入参数、提交；失败时放回参数、文件夹和复制记录，没按备份的文件夹保留备份并标记复查）。三种方式（Core `CombinationRestoreMode`）：Mod 和参数、只切换 Mod（OV-28，不做参数计划）、只恢复参数（OV-27，`PrepareValuesOnly` 只匹配当前已部署且身份一致的 Mod，其余列为跳过，部署清单就是文件夹现状）。它不提问也不显示：预览、提问和结果由调用方负责，调用方从预览到结束持有加载器文件夹（OV-13）。Restores a combination preset (OV-25), moved out of the workspace page for the overlay to use too: the preview (`PrepareAsync`, read only, noting the external folders), the take-over (`TakeOver`, checked against the preview), conflicts (`FindConflictsAsync`) and the run (`RunAsync`: previewed again after every question and stopped when it changed; backed up, removed as backed up, deployed, compared with the preset, values written, committed; a failure puts back the values, folders and copy records, and a folder not as backed up keeps its backup and is marked for review). Three modes (Core `CombinationRestoreMode`): Mods and values, only the Mods (OV-28, no value plan), only the values (OV-27, `PrepareValuesOnly` matches only Mods deployed now with the same identity, lists the rest as skipped, and takes the folder as it is as the deployment). It asks and shows nothing: the caller shows the preview, the questions and the result, and holds the loader folder (OV-13) throughout. |
| `CharacterOutfitService` | 角色搭配（OV-30）：一个角色的 Mod 加上配套的武器、特效和参数，工作区和浮窗共用，存在 `CharacterOutfits`，不和组合预设混放，因为旧版本会把它当成整个仓库恢复。Core `CharacterOutfits` 算出启用、停用、保留、缺失和共用；应用时把“其他仍然启用的 Mod + 这套搭配”交给 `CombinationRestoreService`，所以预览后有任何变化都会停止，备份和回滚也相同。图片（OV-31）按搭配 ID 存在 `PresetPreviewStore`，启动清理时和预设、槽位一起算作在用。导出的文件（OV-32）是 Core `OutfitShareService` 的带版本格式，路径和数值按 `PresetShareService` 的同一套规则校验。Outfits of one character (OV-30): its Mods with the weapon, effects and values that go with them, shared by the workspace and the overlay and kept in `CharacterOutfits`, apart from the combination presets, which an older version would restore for the whole repository. Core `CharacterOutfits` works out what is enabled, disabled, kept, missing and shared; applying gives `CombinationRestoreService` every Mod that stays enabled together with the outfit, so any change since the preview stops it, with the same backup and rollback. Pictures (OV-31) are in `PresetPreviewStore` by outfit id and count as used in the startup cleanup, like those of presets and slots. Exported files (OV-32) are the versioned format of Core `OutfitShareService`, with paths and values checked by the rules of `PresetShareService`. |
| `WorkspaceService` | 工作区显示的内容，有没有工作区页面都在：上次扫描的角色和 Mod、当前角色的 Mod 列表和选中的 Mod、Mod 列表的视图和列宽、本地标签、状态行、扫描仓库（启动时、改路径后、刷新时，包括给新 Mod 建默认槽位）、角色头像（仪表盘也用），以及选择和打开 Mod 文件夹、加载器 Mods 文件夹和启动器、中断的导入记录。仪表盘、命令面板和浮窗读扫描结果；工作区页面显示时把它画出来。What the workspace shows, with or without its page: the characters and Mods of the last scan, the selected character's Mods and the selected Mod, the Mod list's view and widths, local tags, the status line, scanning the repository (at startup, after a path change, on refresh, with Default slots for new Mods), character avatars (the dashboard uses them too), choosing and opening the Mod folder, loader Mods folder and launcher, and interrupted import records. The dashboard, the command palette and the overlay read the scan; the workspace page draws it when it is shown. |
| `ModTrackingService` | 追踪的在线 Mod、更新检查结果、检查更新（Core 的 `GameBananaUpdateChecker` 每次最多查 25 个，见 8.7）和替换为新版本。Tracked online Mods, update checks (Core `GameBananaUpdateChecker`, up to 25 per request, see 8.7) and replacing a Mod with its newer version. |
| `InstallService` | 安装流程：安装事务（备份、提交、撤销、按存储上限清理）、安装前的文件和 INI 冲突检查、断开链接清理、压缩包（格式、解压、导入为一个 Mod 文件夹）、复制归属记录（#107）、副本里用户改过的 .ini（5.1，Core `CopiedModSettings`：停用时留存，再次启用时放回；原 Mod 更新过就不放回并说明）。规则在 Core（`ModInstallTransactions`、`ModFileConflictDetector`、`ModIniConflictDetector`、`ArchiveImportLayout`、`CopyDeploymentLedger`、`InstallBackupPruning`）。The install pipeline: install transactions (backup, commit, undo, pruning by the storage limit), file and INI conflict checks before an install, broken link cleanup, archives (formats, extraction, import as one Mod folder), the copy ownership records (#107) and, since 5.1, the .ini files the user changed in a copy (Core `CopiedModSettings`: kept when the Mod is disabled, put back with the next copy, and left out with a note when the Mod was updated meanwhile); the rules are in Core. |
| `ModToggleService` | 启用或停用一个 Mod（OV-12）：从仓库页移出，主窗口、浮窗和全局快捷键共用。负责计划（目标文件夹、仓库、路径重叠、外来文件夹或链接、同角色旧链接、冲突检查）和提问；执行顺序和失败时撤销什么在 Core 的 `ModToggleRun`（备份、再次核对、删旧、部署、提交；还没写入就失败时丢掉备份，写到一半失败时只放回这次写过的文件夹，提交后失败不撤销）。不依赖页面，进度交给可选的 `IModToggleView`。同一个加载器文件夹一次只做一个变更（OV-13，Core 的 `DeploymentGate`，和组合预设恢复共用）：另一处同时发起的请求直接拒绝，出错后也会释放。Enables or disables one Mod (OV-12), moved out of the repository page so the window, the overlay and global shortcuts share it: it plans and asks, Core's `ModToggleRun` orders the change and decides what a failure undoes. It needs no page; progress goes to an optional `IModToggleView`. One change per loader folder at a time (OV-13, Core's `DeploymentGate`, shared with the combination restore): a request from elsewhere meanwhile is refused, and the folder is freed after an error too. 浮窗用 `CheckAsync`（只读，不提问）和 `RunCheckedAsync`（执行前再次核对）两步（OV-14、OV-15）；浮窗的检查会替换单选角色下 IMM 放进去的副本和链接（OV-16，Core 的 `SameCharacterReplacement`），不是 IMM 放的同名文件夹保留并列出。The overlay uses `CheckAsync` (reads only, asks nothing) and `RunCheckedAsync` (checks again before writing) (OV-14, OV-15); its check replaces the copies and links IMM put there for a single-choice character (OV-16, Core's `SameCharacterReplacement`) and keeps and names folders IMM did not put there. “恢复原皮”（OV-18，`ModToggleService.RestoreOriginal.cs`）用 `SameCharacterReplacement.FindAll` 找出角色下 IMM 放的全部 Mod，一个备份、逐个按备份删除，任何一个失败都放回已删的。The original look (OV-18, `ModToggleService.RestoreOriginal.cs`) takes every Mod of the character IMM put there (`SameCharacterReplacement.FindAll`): one backup, each folder removed as backed up, and a failure on any puts back those already removed. |
| `OnlineState`、`OnlineSourceService`、`OnlineCategoryService`、`CharacterCatalogService`、`ImageService` | 在线页的状态、仓库的在线来源、游戏分类（缓存一天）、角色目录、在线图片缓存。Online page state, a repository's online source, categories (kept a day), character catalogs, the image cache. |
| `GameBananaWebSession` | 点赞用的 GameBanana 网页的登录：保存位置、关闭网页、删除登录。The sign-in of the GameBanana page used for likes: where it lives, closing the page, deleting it. |
| `StorageService` | 设置中的“存储空间”：旧版 Mod（`ModUpdateBackups`）、安装备份、软件更新备份、在线缓存和插件数据的占用与清理；更新或替换 Mod 后按备份上限清理旧版，7 天内的除外。The Storage section of the settings: what older versions of Mods (`ModUpdateBackups`), install backups, app update backups, the online cache and plugin data take, and cleaning them up. After a Mod is updated or replaced, older versions are kept under the backup cap, except those of the last 7 days. |
| `EndfieldBridgeService` | 终末地仓库的内置启动：是否适用、XXMI 位置、启动设置。The integrated Endfield launch. |
| `RepositoryLauncherService` | 运行当前仓库：终末地内置启动及其设置对话框、用游戏的导入器启动 XXMI、或仓库自己的启动器；仪表盘的启动卡片。Running the current repository: the integrated Endfield launch and its settings, XXMI with the game's importer, or the repository's own launcher; the dashboard's launch card. |
| `DiagnosticsService`、`AppLog` | 设置页的诊断报告（去掉路径和密钥的摘要与日志压缩包）；`startup.log` 和 `app-errors.log`。Diagnostic reports from Settings (a sanitized summary and the logs in a zip); startup.log and app-errors.log. |
| `ShortcutPanelService` | 快捷键页和浮窗的工作：读取仓库的 Mod 和它们的绑定、目标窗口、发送按键、全局快捷键、权限提示、以管理员身份重启；从浮窗保存组合预设和单个 Mod 的预设（先向所选窗口发 F10，加载器不写入时由用户决定是否按磁盘上的 `d3dx_user.ini` 保存）；角色识别（`ShortcutPanelService.CharacterFollow.cs`：参考图和文字识别，见 8.6）；槽位图片墙和框选。浮窗“模组”页的收藏和最近使用（`ShortcutPanelService.OverlayLists.cs`，规则在 Core `OverlayFavorites`、`OverlayRecents`）：最近使用只由提交成功的地方调用 `Record…Use` 写入；列表由改动它的操作保存，角色重命名时一起改写、最后保存一次。更多快捷键和轮盘的键（OV-23，`ShortcutPanelService.OverlayHotkeys.cs`，规则在 Core `OverlayHotkeyMap`、`HotkeyRepeatGuard`）：每 0.2 秒看一次最前面的窗口，选中的游戏窗口在前台时才由 `OverlayHotkeyRegistrar` 注册，离开就注销，不安装钩子；执行走浮窗的检查，需要用户决定或失败时调用 `ReviewAsync` 打开浮窗。随机换装（OV-24，`ShortcutPanelService.Shuffle.cs`，Core `ModShuffle`）：抽到的 Mod 走同样的替换，提交成功后才计入这一轮；随机搭配和随机槽位（OV-33）各有自己的轮次，槽位只写参数，不部署。它实现 `IShortcutOverlayActions`。The Shortcuts page's and the overlay's work: the Mods and their bindings, the target window, sending keys, the global hotkey, the privilege notice, restarting elevated; saving presets from the overlay (F10 to the chosen window first); character recognition (`ShortcutPanelService.CharacterFollow.cs`: reference pictures and text recognition, see 8.6); the overlay's stars and recent uses (`ShortcutPanelService.OverlayLists.cs`, rules in Core `OverlayFavorites` and `OverlayRecents`): a use is recorded only where a change has been committed (`Record…Use`), and a list is saved by the action that changes it, so a character rename rewrites both and saves once; the outfit hotkeys (OV-23, `ShortcutPanelService.OverlayHotkeys.cs`, rules in Core `OverlayHotkeyMap` and `HotkeyRepeatGuard`): the front window is looked at five times a second, `OverlayHotkeyRegistrar` registers them only while the chosen game window is in front and gives them back after, no hook is installed, and each goes through the overlay's checks, opening it with `ReviewAsync` when the user has to decide or it failed; a random Mod (OV-24, `ShortcutPanelService.Shuffle.cs`, Core `ModShuffle`) is switched to by the same replace and counts for its round once that is committed, and random outfits and slots (OV-33) have rounds of their own, a slot writing values only; the slot gallery and framing. It implements `IShortcutOverlayActions`. |
| `ShortcutBindingService` | 各 Mod 的快捷键说明和链接（`config.ini`），以及工作区编辑器和在线安装共用的规则：从 Mod 文件读取绑定、自动说明、升级旧版本写的自动说明。The Mods' bindings and links and the rules the workspace editor and the online install share: reading bindings from a Mod's files, automatic descriptions, upgrading old ones. |
| `CharacterRenameReferences` | 角色改名（#108）时迁移各服务里指向该角色的引用，失败时全部还原。Moves every service's references to a renamed character (#108), and puts them back on failure. |
| `AppUpdateService` | 应用自身的更新：检查间隔、读取 GitHub 最新版本、安装目录旁的更新包、下载并校验发布包、启动本地更新程序，以及设置页显示的更新状态。不能自更新的版本只打开发布页。App updates: check intervals, the latest GitHub release, a package beside the install, downloading and verifying a release, starting the local update agent, and what Settings shows about it. |
| `TrayService` | 通知区域图标：开启“最小化到托盘”时，最小化的窗口隐藏到图标；双击或“打开”恢复，菜单显示版本、仓库、Mod 和在线来源，“退出”关闭应用；第二次启动时恢复窗口。The notification area icon: minimizing to it, restoring, its menu and tooltip, and restoring the window on a second launch. |
| `BuiltInRepositories` | 仪表盘“新建仓库”提供的内置游戏仓库。The built-in game repositories the dashboard offers. |
| `IShortcutOverlay` | 窗口控制浮窗的接口（打开、隐藏、切换、刷新）。How the window drives the overlay. |

### 5.3 MainWindow 的 partial 文件 / MainWindow partial files

`MainWindow.xaml.cs` 只保留字段、常量和构造函数；页面专属的代码已在阶段 J 移进 `Pages/`，窗口里留下的是外壳、页面宿主接口和跨页面的功能。
`MainWindow.xaml.cs` holds fields, constants and the constructor; page-specific code moved into `Pages/` in stage J, and the window keeps the shell, the page host interfaces and cross-page features.

| 分组 / Group | `MainWindow.<名称>.cs` |
| --- | --- |
| 外壳 / Shell | `Shell`, `NetworkSettings`（设置页的代理和测试连接 / the proxy setting and connection test）, `TitleBarSearch`, `CommandPalette`（创建 `Controls/CommandPalette`，打开选中的角色或 Mod / creates the palette and opens what it picked）, `Localization`, `Configuration`（窗口位置；设置文件由 `ConfigurationService` 读写 / the window's place; the files are ConfigurationService's）, `Dialogs`, `AppearanceEvents`, `Tray`（设置页的托盘开关，图标是 `TrayService` / the Settings switch; the icon is TrayService）, `SingleInstance`, `UiActionGuard`, `UiDiagnostics`, `WhatsNew`, `FirstRun`, `Features`（搜索里的功能目录“带我去”、仪表板的上手清单、每页一次的提示、标题栏帮助 / the search's feature directory, the dashboard's First steps card, one-time page hints, title bar help） |
| 页面宿主 / Page hosts | `DashboardHost`, `WorkspaceHost`, `OnlineHost`, `UpdatesHost`, `ShortcutsHost`, `SettingsHost` |
| 仓库 / Repositories | `Repositories`, `RepositoryPerformance` |
| 更新与下载 / Updates and downloads | `Updates`（检查间隔选择和 Mod 更新按钮；应用更新是 `AppUpdateService` / the interval pickers and the Mod check button; app updates are AppUpdateService）, `DownloadTasks`（导航里的任务列表 / the task list in the navigation）, `Storage`（设置里的存储空间，由 `StorageService` 统计和清理 / the Storage section of the settings; `StorageService` measures and cleans up） |
| 收藏与辅助功能 / Favorites and accessibility | `ProductivityFeatures`（系统辅助功能、收藏 / system accessibility settings, favorites）。快捷键页和浮窗的代码在 `ShortcutPanelService`，`ShortcutsHost` 只打开页面并连接服务 / the Shortcuts code is `ShortcutPanelService`; `ShortcutsHost` opens the page and attaches the service |

### 5.4 浮窗 / Overlay

图：浮窗是不抢焦点的置顶窗口（`ShortcutOverlayWindow`，`WS_EX_NOACTIVATE`），内容由 `ShortcutOverlayController` 搭建。按钮的动作经 `IShortcutOverlayActions` 交给 `ShortcutPanelService`（发送按键、F10、保存预设、切换槽位；阶段 J finish 第 8b 步从窗口原样移出）；位置和贴边的计算在 Core 的 `OverlayLayoutPolicy`。
Diagram: the overlay is a non-activating always-on-top window (`ShortcutOverlayWindow`, `WS_EX_NOACTIVATE`) whose content `ShortcutOverlayController` builds. Its actions go through `IShortcutOverlayActions` to `ShortcutPanelService` (send keys, F10, save presets, switch slots; moved unchanged from the window in stage J finish, step 8b); placement and snapping are computed by `OverlayLayoutPolicy` in Core.

图（4.9.0）：导览和角色识别。导览由控制器的 `Guide` 部分搭建，“核心/常用”标签来自 `FeatureCatalog`；角色识别由 `ShortcutPanelService` 驱动，截图优先走 DXGI，比较和读名字的规则都在 Core，可以单独测试。
Diagram (4.9.0): the tour and character recognition. The controller's `Guide` part builds the tour, with core and common marks from `FeatureCatalog`; `ShortcutPanelService` drives recognition, capturing through DXGI first, and the comparison and name rules live in Core where they are tested on their own.

```mermaid
flowchart TB
  subgraph win["Overlay window"]
    direction TB
    OW["ShortcutOverlayWindow<br/>title bar, size, place, fade"]
    OC["ShortcutOverlayController<br/>content"]
    GD["Controller.Guide<br/>first-use tour"]
  end
  OLP["OverlayLayoutPolicy<br/>Core.Layout"]
  FC["FeatureCatalog<br/>core and common"]
  VM["ShortcutPageViewModel"]
  SP["ShortcutPanelService"]
  subgraph rec["Character recognition"]
    direction TB
    CF["CharacterFollow<br/>every 0.7 s"]
    DD["DesktopDuplicationCapture<br/>DXGI"]
    SC["CharacterScreenCapture<br/>screen DC"]
    IM["CharacterImageMatcher<br/>Core.Online"]
    TR["CharacterTextReader<br/>Windows.Media.Ocr"]
    NR["CharacterNameReader<br/>Core.Online"]
  end
  OW --> OC
  OW --> OLP
  OC --> GD
  GD --> FC
  OC --> VM
  OC -->|"IShortcutOverlayActions"| SP
  SP --> CF
  CF --> DD
  CF -.->|"fallback"| SC
  CF -->|"pictures first"| IM
  CF -->|"then text"| TR
  TR --> NR
```

- 窗口：自己画的标题栏是拖动区域；显示和收起时淡入淡出并轻微缩放（减少动画时不播放）；高度跟随内容；可调大小；按显示器（设备名加分辨率）以 DIP 记住位置，保存在 `beta-shell.json` 的 `OverlayPlacements`；拖到工作区边缘 16 DIP 内贴边；跟随应用主题。
  Window: its own title bar is the drag region; it fades and scales slightly when shown and hidden (not with reduced motion); the height follows the content; it can be resized; its place is remembered per display in DIP (`OverlayPlacements` in `beta-shell.json`); it snaps within 16 DIP of an edge; it follows the app theme.
- 内容：标题栏（状态圆点、Mod 名称、状态图标、⋯ 菜单、关闭）、Mod 和目标窗口、发送开关、状态槽位、键帽、“保存预设”下拉按钮。需要用户处理的失败由 `ShortcutPageViewModel.ReportError` 标记，显示成红色 `InfoBar`。
  Content: title bar (status dot, Mod name, status icon, ⋯ menu, close), Mod and target window, send switch, state slots, key caps, the Save preset drop-down. Failures the user must act on are marked by `ShortcutPageViewModel.ReportError` and shown as a red InfoBar.
- 角色识别（4.9.0）：浮窗的“自动识别角色”开关、状态行和“记住当前角色”由 `ShortcutPanelService.CharacterFollow.cs` 驱动。终末地的仓库（5.0.0）先看左下角的队伍栏（`ShortcutPanelService.SquadBar.cs`）：Core 的 `SquadBar` 找白色圆环在哪一格、比较那一格头像的细节（减去周围平均色后的相关系数，同一干员 0.8 以上，不同干员 0.6 以下），`SquadBarFollow` 连续两次一致才算认出，没有名字的头像停留 1.2 秒后由浮窗询问；战斗外游戏隐藏队伍栏，它记住四个位置上次是谁，`WatchSquadKeys` 只读 F1–F4 和 Q（游戏在最前面时；游戏平时隐藏鼠标的话，鼠标可见时不算），据此判断换到了谁，队伍栏再出现时以圆环为准；看不到队伍栏时还按名字读角色详细界面（`SquadBar.NameArea` 或用户框的区域），这时不算“角色出场”。其他游戏每隔 0.25 到 0.6 秒截取框选区域，间隔随一次识别的耗时变长（`DesktopDuplicationCapture.cs` 用 DXGI Desktop Duplication，不行时（包括 HDR 显示器）退回 `CharacterScreenCapture.cs`），用 `CharacterTextReader.cs`（Windows.Media.Ocr）读文字，读不到名字时由 Core 的 `HudTextFinder` 把浅色文字逐块抠出来、白底黑字并排画两遍再读，再由 Core 的 `CharacterNameReader` 和角色名、别名比较（单个汉字的名字必须独占一行）；没有名字时和参考图比较（Core 的 `CharacterImageMatcher`，每个角色最多 6 张，同一画面只属于一个角色）；连续 3 次一致才切换。
  Character recognition (4.9.0): the overlay's Recognise character switch, status line and Remember character are driven by `ShortcutPanelService.CharacterFollow.cs`. In a repository for Endfield (5.0.0) the squad bar at the lower left is looked at first (`ShortcutPanelService.SquadBar.cs`): Core `SquadBar` finds the place with the white ring and compares the detail of the portrait there (the correlation after taking away the mean around each cell: above 0.8 for the same operator, below 0.6 for two), `SquadBarFollow` needs two equal looks, and a portrait without a name is asked about on the overlay after 1.2 seconds. Outside of fights the game hides the bar: it remembers who stood at each place, and `WatchSquadKeys` reads F1 to F4 and Q (only with the game in front, and not while the pointer shows if the game hides it in the field) to tell who was switched to, until the ring decides again. Without a bar the name on an operator's page is read (`SquadBar.NameArea`, or the region the user drew), which does not count as coming into the field. For other games the region is captured every 0.25 to 0.6 seconds, longer where a look costs more (`DesktopDuplicationCapture.cs` with DXGI Desktop Duplication, falling back, on an HDR display too, to `CharacterScreenCapture.cs`) and read with `CharacterTextReader.cs` (Windows.Media.Ocr); where no name is found, Core `HudTextFinder` cuts the light text out piece by piece and it is read again, twice side by side in black on white. Core `CharacterNameReader` matches it to names and aliases (a name of one character has to be alone on its line). Without a name the region is compared with the reference pictures (Core `CharacterImageMatcher`, up to 6 per character, one picture belonging to one character only); three equal results in a row switch.
- 迷你工具栏（OV-09）：`Overlay/ShortcutOverlayController.Toolbar.cs` 把浮窗收成标题栏那一行（`OverlayToolbar` 存在 `beta-shell.json`），用的是“模组”页自己的切换和检查；宽度不够时按 `OverlayLayoutPolicy.ToolbarExtras` 依次收起随机、撤销和菜单。需要用户决定或阅读时用 `SuspendToolbar` 展开，处理完 `ResumeToolbar`。窗口在屏幕底部展开时上移，收回时回到原位（`ShortcutOverlayWindow.SetToolbar`）。
  Mini toolbar (OV-09): `Overlay/ShortcutOverlayController.Toolbar.cs` reduces the overlay to its title bar row (`OverlayToolbar` in `beta-shell.json`) and uses the Mods page's own steps and checks; `OverlayLayoutPolicy.ToolbarExtras` says which of random, undo and the menu fit. `SuspendToolbar` opens the whole panel while there is something to decide or read, `ResumeToolbar` closes it again. At the bottom of the screen the panel opens upward and the row returns to its place (`ShortcutOverlayWindow.SetToolbar`).
- 悬浮球（OV-10）：`Overlay/ShortcutOverlayController.Ball.cs` 和 `ShortcutOverlayWindow.ShowBall/HideBall`。没有第二个窗口：浮窗自己缩成 48 DIP 的圆形（`SetWindowRgn`），所以页面、大小、截图时排除浮窗等都照旧。球是一个按钮，移动超过 `OverlayLayoutPolicy.DragDistance` 才算拖动；位置按显示器存在 `beta-shell.json` 的 `OverlayBallPlacements`。
  Ball (OV-10): `Overlay/ShortcutOverlayController.Ball.cs` and `ShortcutOverlayWindow.ShowBall/HideBall`. There is no second window: the overlay's own gets 48 DIP small and round (`SetWindowRgn`), so its page, its size and leaving it out of captures work as before. The ball is a button; beyond `OverlayLayoutPolicy.DragDistance` it is dragged instead of clicked. Its place is kept per display in `OverlayBallPlacements` (`beta-shell.json`).
- 选择轮盘（OV-37）：`ShortcutPanelService.Wheel.cs` 在快捷键按住期间每 15 ms 看一次按键、鼠标和前台窗口；选哪一个、只结束一次、不出屏幕由 Core 的 `OverlayWheel` 和 `OverlayWheelSession` 决定；`OverlayWheelWindow` 只负责显示，鼠标会穿过它。`WheelPointer` 在游戏隐藏鼠标时改读鼠标自己的移动（raw input，只在轮盘打开时）。停在有预设的 Mod 上（Core 的 `OverlayWheelDwell`）会换成它的状态槽位；选中一个就先启用 Mod，再由 `SlotService` 写入数值，两件事只发一次重载键。
  Selection wheel (OV-37): while its hotkey is held `ShortcutPanelService.Wheel.cs` looks at the key, the mouse and the window in front every 15 ms; which entry is chosen, that it ends once and that it stays on the screen is decided by `OverlayWheel` and `OverlayWheelSession` in Core; `OverlayWheelWindow` only shows it and lets the mouse through. When the game hides the pointer, `WheelPointer` reads the mouse's own moves (raw input, only while the wheel is open). Staying on a Mod with presets (`OverlayWheelDwell` in Core) shows its state slots instead; choosing one enables the Mod, then `SlotService` writes the values, with one reload key for both.
- 鼠标侧键：Windows 不把鼠标键当作快捷键，所以 `SideButtonWatcher` 只在游戏窗口在前、并且设了侧键时，大约每秒看 60 次两个侧键的状态（不装钩子，游戏也会收到）；按下时哪个操作生效由 Core 的 `OverlayHotkeyMap.ForMouse` 决定，单独的侧键在按着 Shift 跑步时也算。
  Side buttons: Windows has no hotkeys for mouse buttons, so `SideButtonWatcher` reads the two buttons about 60 times a second, only while the game window is in front and one is assigned (no hook; the game gets them too). `OverlayHotkeyMap.ForMouse` in Core says which action a press means; a button alone also counts while Shift is held to run.
- 按住 Alt 点开关（5.1）：终末地在大世界里按住 Alt 才有鼠标。EFMI 的 Mod 仍发送按键，`ShortcutInputService.Alt.cs` 先放开 Alt 再发，之后把它按回去；游戏会把鼠标拉回画面中央，`PointerGuard` 和 Core 的 `PointerKeeper` 负责放回原处，但还不能每次都成功（已知问题）。EFF 的 Mod 不发送按键：Core 的 `EffSwitch` 算出下一个值，由 `EffReload` 写入并让 EFF 重新读取（见 8.8）。
  Clicking with Alt held (5.1): in the open world Endfield shows the pointer only under Alt. For EFMI Mods the key is still sent: `ShortcutInputService.Alt.cs` lifts Alt, sends it and presses Alt again. The game pulls the pointer to the middle; `PointerGuard` with Core `PointerKeeper` puts it back, which does not work every time yet (a known issue). EFF Mods get no key: Core `EffSwitch` works out the next value, and `EffReload` writes it and has EFF read it (see 8.8).
- 性能页（5.1，只在 EFF 仓库）：`Overlay/ShortcutOverlayController.Performance.cs` 显示 Core `EffPerformance` 从 `eff_log.txt` 读到的帧率和帧时间（EFF 每 30 秒写一次），以及用户在 EFF 面板里导出的最新报告。
  Performance page (5.1, EFF repositories only): `Overlay/ShortcutOverlayController.Performance.cs` shows the frame rate and times Core `EffPerformance` reads from `eff_log.txt`, which EFF writes every 30 seconds, and the newest report exported in EFF's panel.
- 导览（4.9.0）：`Overlay/ShortcutOverlayController.Guide.cs` 在第一次打开时逐个指出各部分并标注核心或常用（`FeatureCatalog.Ranks`），看过后在 `beta-shell.json` 记下 `OverlayGuideSeen`。
  Tour (4.9.0): `Overlay/ShortcutOverlayController.Guide.cs` points out each part on the first open and marks it core or common (`FeatureCatalog.Ranks`); `OverlayGuideSeen` in `beta-shell.json` records that it was shown.

### 5.5 其他界面类 / Other UI classes

| 文件 / File | 作用 / Role |
| --- | --- |
| `Program.cs`, `App.xaml(.cs)` | 入口、单实例、全局异常记录。Entry point, single instance, unhandled-exception logging. |
| `UiText.cs`、`UiMessage.cs` + `Strings/*.json` | 界面文案，每种语言一个文件（嵌入资源）。UI text, one embedded file per language. |
| `Themes/Tokens.xaml`、`Styles/Controls.xaml`、`Styles/Pages.xaml` | 设计令牌（画刷、间距、圆角）和共用控件样式。Design tokens and shared control styles. |
| `Dialogs/` | 每个对话框一个类，由 `DialogService` 显示。One class per dialog, shown by `DialogService`. |
| `Controls/CommandPalette.cs` | Ctrl+K 命令面板：搜索页面、命令、全部功能（`Services/FeatureCatalog.cs`，写明位置和快捷键）、角色和当前仓库的所有 Mod，按组显示；“详细”样式不输入文字就按页面列出全部功能。选中一行只导航、选择或指出位置（`Controls/Spotlight.cs`），不部署。The Ctrl+K palette: one grouped search over pages, commands, every feature with its place and shortcut (`Services/FeatureCatalog.cs`), characters and Mods; the detailed style lists every feature before anything is typed. A pick only navigates, selects or points at a place (`Controls/Spotlight.cs`). |
| `ShortcutInputService.cs`, `ShortcutProcessSecurity.cs`, `ShortcutPanelHotkey.cs` | 用 `SendInput` 发送按键、检查进程权限、注册全局快捷键。Sends keys with `SendInput`, checks process integrity, registers the global hotkey. |
| `DesktopDuplicationCapture.cs`、`CharacterScreenCapture.cs`、`CharacterTextReader.cs` | 角色识别：用 DXGI Desktop Duplication 只把框选区域从显卡拷回内存（跨显示器、旋转屏、模式切换等情况退回屏幕截图）；用 Windows.Media.Ocr 读区域里的文字。Character recognition: copies only the chosen region from the graphics card with DXGI Desktop Duplication (falling back to a screen capture across displays, on a rotated display or after a mode change), and reads the region's text with Windows.Media.Ocr. |
| `Online*Adapter.cs` | 在线页状态与图片加载的适配层（与 Core 测试共用）。Adapters for online page state and image loading, also compiled into Core tests. |
| `UiCrashDiagnostics.cs` | 界面崩溃的本地诊断。Local diagnostics for UI crashes. |
| `Models/` | 窗口使用的记录与配置类型，每个类型一个文件（如 `BetaShellConfig`、`WorkspaceRepository`、`ModPersistentSlot`）。Records and configuration types, one per file. |
| `Controls/` | XAML 控件：`PageHeader`、`EmptyState`、`KeyVisual`（键帽）、`OnlineModRow`、`OnlineModTile`、`PaneSplitter`、`FlowPanel`（在线页子分类标签换行排列 / wraps the Online subcategory chips）、`ScrollGutter`（给滚动条留位置，不盖住按钮 / room for a scroll bar so that it covers no button）、`PluginJobView`（插件的进度、步骤和日志 / a plugin's progress, step and log）；`DelegateElementFactory` 让代码构建的 `ItemsRepeater` 只创建可见行。XAML controls; `DelegateElementFactory` lets code-built repeaters create only visible rows. |
| `ViewModels/` | 可绑定的 ViewModel：设置、仪表盘、仓库卡片、路径、工作区（角色列表、Mod 列表、详情）、在线页与卡片、更新、快捷键。Bindable view models for each page. |

### 5.6 写法 / How pages are written

- **控件**放在 `src/WinUI3/Controls`，是 XAML `UserControl`，用 `x:Bind` 绑定。通用控件用依赖属性对外暴露；页面控件只绑定自己的 ViewModel。
  **Controls** are XAML `UserControl`s in `src/WinUI3/Controls`, bound with `x:Bind`. Shared controls expose dependency properties; page controls bind only to their own view model.
- 每个页面用 `PageHeader`：一行标题，说明放在 ⓘ 提示里，右侧放操作按钮（`Actions`）。
  Every page uses `PageHeader`: a one-line title, the description in the ⓘ tooltip and actions on the right.
- **ViewModel** 放在 `src/WinUI3/ViewModels`，命名 `<名称>ViewModel`，`public sealed partial class`，继承 CommunityToolkit.Mvvm 的 `ObservableObject`。属性写成字段加 `SetProperty`（不用字段上的 `[ObservableProperty]`，MVVMTK0045）；操作用 `[RelayCommand]`。ViewModel 不引用控件、不调用 `T()`；需要窗口做的事通过构造函数传入 `Func<Task>` 或接口。
  **View models** live in `src/WinUI3/ViewModels`, named `<Name>ViewModel`, `public sealed partial class`es deriving from `ObservableObject`. Properties are a field plus `SetProperty` (no field-based `[ObservableProperty]`, MVVMTK0045); actions are `[RelayCommand]`s. View models reference no controls and do not call `T()`; work only the window can do comes in through constructor `Func<Task>`s or interfaces.
- **布局**：页面在自己的 `SizeChanged` 里按自身宽度排版；断点和列数写成 `Core/Layout` 里的策略并补测试（如 `DashboardLayoutPolicy`、`SettingsLayoutPolicy`）。
  **Layout**: a page lays itself out in its own `SizeChanged` from its own width; breakpoints and column counts are policies in `Core/Layout` with tests.
- 用名字（`x:Name`）找控件，不用 `Children[n]`；代码里创建的控件设置 `AutomationProperties.AutomationId`，界面测试才不依赖语言。
  Find elements by `x:Name`, never by position; give controls built in code an `AutomationProperties.AutomationId` so UI tests do not depend on the language.

## 6. Core 模块 / Core modules

图：Core 的目录按功能分组。`Infrastructure` 提供路径安全、不跟随链接的目录操作和错误标记，被其他模块共用；`Layout` 只放与控件无关的布局计算。
Diagram: Core's folders grouped by purpose. `Infrastructure` (path safety, link-safe tree operations, error tags) is shared by the others; `Layout` holds only control-free layout calculations.

```mermaid
flowchart TB
  subgraph files["Mods and files"]
    direction LR
    Dep["Deployment"]
    Arc["Archives"]
    Pre["Presets"]
    Rep["Repository"]
  end
  subgraph net["Online and updates"]
    direction LR
    Onl["Online"]
    Upd["Updates"]
  end
  subgraph other["App and input"]
    direction LR
    Cfg["Configuration"]
    Sc["Shortcuts"]
    Lay["Layout"]
    End["Endfield"]
  end
  subgraph ext["EFF, plugins and AI"]
    direction LR
    Eff["Eff"]
    Plg["Plugins"]
    Ai["Ai"]
  end
  Inf["Infrastructure"]
  files --> Inf
  net --> Inf
  other --> Inf
  ext --> Inf
```

| 目录 / Folder | 内容 / Contents |
| --- | --- |
| `Archives` | `ArchiveExtractor`（ZIP、7-Zip、Bandizip、Windows tar）、RAR5 与 7-Zip 清单校验、错误分类、导入布局（`ArchiveImportLayout`：最多去掉 4 层单文件夹包装，更新时按原有 INI 路径保持深度）。Extraction, listing checks, error kinds, import layout (up to 4 levels of single-folder wrapping removed; updates keep the depth of the existing INI paths). |
| `Eff` | 终末地的 EFF（5.1）：安装检查与安装（`EffInstallation`、`EffInstaller`、`EffReleases`）、`mod.ini` 清单（`EffModManifest`）、`state.ini` 的读写（`EffStateEngine`）、让运行中的 EFF 重新读取并从日志确认（`EffReload`）、不重建模型地设置参数（`EffValueKeys`）、开关（`EffSwitch`）、链接（`EffLinks`）、快速检查与作者工具的完整检查（`EffModCheck`、`EffTools`）、转换后微调（`EffModTuning`）、重新转换时接过原来的编号、开关、参数和图片（`EffModCarryOver`，5.2）、性能数据（`EffPerformance`）、判断 Mod 属于哪种加载方式（`ModLoaderDetection`）。都是按 EFF 的公开格式自己写的，不含 EFF 的代码。Endfield's EFF (5.1): inspecting and installing it, the `mod.ini` manifest, reading and writing `state.ini`, having a running EFF read again with the answer taken from its log, setting values without a new model, switches, links, the quick check and the full one with the author's tools, small changes after a conversion, taking over the id, switches, values and pictures of a Mod that is converted again (`EffModCarryOver`, 5.2), performance figures, and telling which loader a Mod is for. Written from EFF's public formats; it contains none of EFF's code. |
| `Plugins` | 插件（5.1）：`plugin.json` 的内容（`PluginInfo`）、列表、安装和存放位置（`PluginStore`）、调用插件程序并逐行读取回答（`PluginProgram`）、结果的命名和来源记录（`PluginResults`；5.2 起每个结果带 `.imm-plugin.json`，写明插件、版本和选项，据此标出“可更新”）。Plugins (5.1): what `plugin.json` says, the list, installing and where things lie, calling a plugin's program and reading its answers line by line, and naming the results and noting where they come from (since 5.2 each has a `.imm-plugin.json` with the plugin, its version and the options, by which those that can be renewed are told). |
| `Ai` | AI 工具接口（5.1）：标准输入输出上的 MCP 服务（`AiToolServer`）和通往运行中管理器的命名管道（`AiToolPipe`，只有同一用户能打开，不开放网络端口）。The AI tools interface (5.1): an MCP server over standard input and output, and the named pipe to the running manager, which only the same user can open; no network port. |
| `Configuration` | `config.ini` 读写、原子写入与损坏恢复（`ConfigurationFileStore`）、主题偏好、“新功能”何时显示（`WhatsNewPolicy`）、首次安装的页面提示（`PageHints`）。config.ini, atomic writes and recovery, theme preference, when What's New shows, the page hints of a first install. |
| `Deployment` | 部署布局与按角色单选/多选、目录联接、安装事务与回滚、复制记录（`CopyDeploymentLedger`）、文件与 INI 冲突检测、组合部署、旧库整理导入、保留副本里改过的设置（`CopiedModSettings`）、角色文件夹规划（`CharacterFolderPlanner`：新文件夹用仓库里更常见的那种语言命名，一样多时跟随界面语言；放着 Mod 的文件夹不当成角色文件夹）。Layout and selection, junctions, transactions, copy records, conflicts, combination deployment, library import, keeping the settings changed in a copy, and planning character folders (a new one is named in the language most folders use, the interface language on a tie; a folder that holds a Mod is not taken for a character's). |
| `Presets` | 组合预设与恢复预览、组合包、持久参数引擎、变体导入、`d3dx_user.ini` 快照、热重载（`LoaderHotReload`）、保存前刷新加载器状态（`LoaderStateCapture`）、方案分享、默认槽位、菜单状态变量、预设图片、加载器自动保存间隔。Presets, bundles, persistent state, snapshots, hot reload, flush-before-capture, sharing, Default slots, preset pictures. |
| `Online` | 所有在线请求与解析（GameBanana 列表、分类和下载数，角色目录，翻译，图片）、`OnlineHttpClientFactory`（含测试样例模式 `IMM_ONLINE_FIXTURES`；平时用 `SwitchableHttpHandler`：压缩、10 秒连接超时、连接最多复用 2 分钟、改代理后换新的连接池，翻译请求遇到 429 时只换自己的连接池）、图片和翻译的内存缓存（`OnlineImageMemoryCache`、`OnlineTranslationCache`）、代理设置（`NetworkProxy.cs`：`SwitchableWebProxy` 在每次请求时读取当前设置，`NetworkReachability` 用于测试连接）、下载调度与日志（`OnlineDownloadScheduler`、`DownloadTaskJournal`）、分段下载和断点续传（`ArchiveTransfer`、`UnfinishedDownload`，5.2，见[下载服务](./Online-Download-Service.md)）、浏览与排序策略、请求冷却、内嵌 GameBanana 网页能打开的地址（`GameBananaWeb`）、批量检查更新（`GameBananaUpdateChecker`）、在线展示图的挑选和按同一张图分组（`OnlinePreviewSelectionPolicy`）、不下载就判断在线 Mod 属于 EFF 还是 EFMI（`GameBananaModFiles`）、把网站不能筛选的结果逐页汇总（`OnlineGathering`，EFF 专区），以及角色识别的规则（`CharacterImageMatcher` 比较参考图，`CharacterNameReader` 把读到的文字对应到角色名和别名）。Every online request and its parsing, the HTTP client factory with sample mode and its handler (compression, connect timeout, bounded connection lifetime, a new pool after a proxy change), in-memory image and translation caches, the proxy setting (a proxy that reads the current choice on every request) and the connection test, download scheduling and journal, downloads in parts that go on where they ended (`ArchiveTransfer`, `UnfinishedDownload`, 5.2, see the [download service](./Online-Download-Service.md)), browse and sort policies, cooldown, which addresses the embedded GameBanana page may open, batched update checks (`GameBananaUpdateChecker`), choosing and grouping online screenshots (`OnlinePreviewSelectionPolicy`), telling EFF from EFMI Mods without downloading them (`GameBananaModFiles`), gathering what the site cannot filter page by page (`OnlineGathering`, the EFF zone), and the character recognition rules (`CharacterImageMatcher` for reference pictures, `CharacterNameReader` for matching read text to names and aliases). |
| `Shortcuts` | INI 按键扫描与缓存、按键计划、描述格式化、游戏窗口识别、权限策略、分辨鼠标是用户移动的还是游戏移动的（`PointerKeeper`）。Key binding scanning and cache, key plans, descriptions, game window detection, privilege policy, telling the user's pointer moves from the game's. |
| `Updates` | 版本与发布策略（`ApplicationReleasePolicy`）、读取最新版本、下载与 SHA-256 校验（`ApplicationUpdateClient`）、Mod 更新替换与恢复、旧版 Mod 备份的清理（`ModUpdateBackups`，5.2）、更新页列表的状态、筛选、搜索与排序。Release policy, latest release, download and checksum, Mod update replacement, cleaning up older Mod versions (`ModUpdateBackups`, 5.2), Updates list policies. |
| `Repository` | 仓库扫描、仪表盘计数与路径状态、角色文件夹头像、Mod 预览图（`ModPreviewImagePolicy`：排除 INI 引用的贴图、候选顺序、不覆盖已有文件的保存路径）、命令面板搜索、工作区策略、通过 XXMI 启动、批量集合、性能记录、刷新时沿用没变的条目以免列表抖动（`RepositoryRefresh`）、Mod 大小（`ModFolderSize`）。Scanning, dashboard counts and path status, avatars, Mod previews (`ModPreviewImagePolicy`: leaving out textures referenced by INI files, candidate order, save paths that never overwrite), command palette search, workspace policies, XXMI launch, batch collections, keeping unchanged entries on a refresh so that lists stay still, Mod sizes. |
| `Endfield` | 桥接迁移与资格判断、干员目录解析、内置干员表（嵌入资源）、启动参数里的图形模式（`EndfieldGraphics`：Vulkan 或 DX11）、只读的 Mod 兼容检查（`EndfieldModCompatibility`：EFMI 版本、XXMI DLL、旧匹配写法、RabbitFX、Intel 合并骨架）。Bridge integration, operator catalog, embedded operator list, the graphics mode in the start arguments (Vulkan or DX11), the read-only Mod compatibility check. |
| `Layout` | 窗口、弹窗和页面布局策略：仪表盘、在线、设置（`SettingsLayoutPolicy`）、快捷键、更新、浮窗（`OverlayLayoutPolicy`）。Window, dialog and page layout policies, including the overlay's placement. |
| `DeveloperTools` | 开发者工具和主程序共用的只读检查：安装位置（`DeveloperToolsLocation`）、复制记录与槽位检查（`StateRecordAudit`）、日志解析（`LogReader`）、缓存清单与清除规则（`CacheInventory`）、语言文件比较（`LanguageFileComparer`）、诊断统计（`DiagnosticSummary`）。Read-only checks shared by the Developer Tools and the app. |
| `Infrastructure` | 路径安全（`PathSafety`）、不跟随链接的目录操作（`SafeDirectoryTree`）、错误标记（`ErrorTags`）、恢复用 JSON、日志轮换、单实例策略、以管理员身份启动（`StartupElevation`）、给有文件被打开的文件夹改名（`FolderMove`）。Path safety, link-safe tree operations, error tags, recovery JSON, log rotation, single instance, starting as administrator, renaming a folder while files in it are open. |

## 7. 数据与状态 / Data and state

图：谁写哪些文件。设置和仓库在 `beta-shell.json`；SQLite 数据库是可重建的缓存；加载器的 `d3dx_user.ini` 和目标 Mods 文件夹属于用户，只在用户操作时写入，写入前备份。
Diagram: who writes which files. Settings and repositories are in `beta-shell.json`; the SQLite database is a re-creatable cache; the loader's `d3dx_user.ini` and the target Mods folder belong to the user and are written only on user actions, with a backup first.

```mermaid
flowchart LR
  subgraph writers["Writers"]
    direction TB
    SCS["ShellConfigService"]
    ADS["AppDataStore"]
    IMG["ImageService"]
    GBW["GameBananaWebSession"]
    DEP["Core.Deployment"]
    PRE["Core.Presets"]
    SPS["ShortcutPanelService"]
    ODS["OnlineDownloadService"]
    EFS["EffService<br/>Core.Eff"]
    PLS["PluginService"]
    UPD["Updater"]
  end
  subgraph app["WinUI3 folder"]
    direction TB
    BSJ["beta-shell.json<br/>config.ini"]
    DB["cache/app-index.db"]
    CI["cache/online-images"]
    WVP["cache/<br/>gamebanana-webview2"]
    BK["backups/"]
    SN["snapshots/"]
    CR["character-references/"]
    PLC["cache/plugins<br/>cache/eff"]
  end
  subgraph user["User folders"]
    direction TB
    TM["Target Mods folder"]
    UI["d3dx_user.ini"]
    MF["Mod folders<br/>preview images"]
    EG["Game folder<br/>EFF, state.ini"]
    PLD["IMM-Plugins<br/>plugin downloads"]
  end
  SCS --> BSJ
  ADS --> DB
  IMG --> CI
  GBW --> WVP
  DEP --> TM
  DEP --> BK
  PRE --> UI
  PRE --> SN
  SPS --> CR
  ODS --> MF
  EFS --> EG
  EFS --> PLC
  EFS --> BK
  PLS --> PLC
  PLS --> PLD
  PLS --> MF
  UPD --> BK
```

| 位置 / Location | 内容 / Contents | 写入方 / Written by |
| --- | --- | --- |
| `WinUI3/config.ini` | 主题、语言、快捷键说明、Mod 链接、在线安装来源（值为 Base64）。Theme, language, shortcut notes, Mod links, install origins (Base64 values). | `ConfigurationService`、`ShellConfigService` |
| `WinUI3/beta-shell.json` | 仓库与路径（`Repositories`）、当前页面与界面状态、在线偏好、组合预设（`ConfigurationProfiles`）、状态槽位（`ModPersistentSlots`）、复制记录（`CopyDeployments`）、浮窗设置与位置（`OverlayPlacements`）、网络代理（`NetworkProxy`、`NetworkProxyAddress`）、已看过的“新功能”和浮窗导览（`OverlayGuideSeen`）、本地标签和手动选的封面（`LocalLibraries`）；5.1 起还有仓库的加载方式（`ModLoader`）和让路时停用的 Mod（`PausedMods`）、`AllowBothEndfieldLoaders`、插件选项（`PluginChoices`）、AI 工具开关（`AiTools`）、以管理员身份启动（`StartAsAdministrator`）。Repositories, UI state, online preferences, presets, state slots, copy records, overlay settings and places, the network proxy, the What's New and overlay tour markers (`OverlayGuideSeen`), local tags and chosen covers (`LocalLibraries`); since 5.1 also a repository's loader (`ModLoader`) and the Mods paused for the other one (`PausedMods`), `AllowBothEndfieldLoaders`, plugin options (`PluginChoices`), the AI tools switch (`AiTools`) and `StartAsAdministrator`. | `ConfigurationService`、`ShellConfigService` |
| `WinUI3/cache/app-index.db` | SQLite：在线分页、角色目录、详情、指标、收藏、仓库索引。Online pages, characters, details, metrics, favorites, repository index. | `AppDataStore` |
| `WinUI3/cache/online-images` | 在线图片缓存，可重新生成。Re-creatable image cache. | `ImageService` |
| `WinUI3/cache/gamebanana-webview2` | 点赞用的 GameBanana 网页的 WebView2 配置文件（含登录）。The WebView2 profile of the GameBanana page, including its sign-in. | WebView2；`GameBananaWebSession` 删除 / deletes |
| `WinUI3/cache/plugins` | 已安装插件的程序（`installed/<id>`）和下载中的安装包。Installed plugins' programs and their packages while downloading. | `PluginService` |
| `WinUI3/cache/eff` | 下载的 EFF 安装包和作者的检查工具，可重新下载。EFF's package and its author's checking tools; can be downloaded again. | `EffService` |
| `<盘符>:\IMM-Plugins\<插件 id>` 或 / or `%LOCALAPPDATA%\IMM\<id>` | 插件自己下载和保留的文件（Endfield Studio、Blender 等，2–3 GB），移除插件时一起删除。不放在程序文件夹里，是因为其中的路径很长，会超过 Windows 的 260 个字符；程序在系统盘或该位置不能写时用第二个位置。What a plugin downloads and keeps (Endfield Studio, Blender and so on, 2 to 3 GB), removed with the plugin. It is not in the app's folder because its long paths would pass Windows' 260 characters; the second place is used when the app is on the system drive or the first cannot be written. | 插件程序 / the plugin's program |
| `WinUI3/snapshots/user-ini`、`snapshots/preset-previews` | 整份 `d3dx_user.ini` 快照；状态槽位与组合预设的图片（不进诊断报告）。Whole `d3dx_user.ini` snapshots; preset pictures (never in diagnostics). | `Core.Presets` |
| `WinUI3/character-references` | 每个仓库一个文件：角色识别的参考图、终末地队伍栏的头像（每个角色最多各 6 张）和每个角色优先的 Mod。One file per repository: recognition references and squad bar portraits (up to 6 of each per character) and each character's preferred Mod. | `ShortcutPanelService` |
| `WinUI3/backups` | 配置备份、安装事务备份、软件更新备份（`backups/updates`）、终末地启动设置与恢复点；5.1 起还有副本里改过的设置（`copied-settings`）和 EFF 的备份：被安装替换的文件（`eff-install`）、`eff.ini`（`eff-settings`）、`state.ini`（`eff-state`）、AI 微调前的文件（`eff-tuning`）。Configuration, install, update and Endfield launch backups; since 5.1 also settings changed in copies (`copied-settings`) and EFF's: files an install replaced (`eff-install`), `eff.ini` (`eff-settings`), `state.ini` (`eff-state`) and files before a change through the AI tools (`eff-tuning`). | Core、更新器、启动组件 / Core, updater, launch component |
| `WinUI3/diagnostics` | 快捷键发送记录、界面操作记录、崩溃诊断。Shortcut send log, UI action trail, crash diagnostics. | 主程序 / Application |
| 加载器的 `d3dx_user.ini` / the loader's `d3dx_user.ini` | 加载器保存的 `global persist` 值；只在用户操作时读写，写入前备份。Loader-saved persistent values; read or written only on user actions, backed up first. | `ModPersistentPresetEngine`、`LoaderHotReload` |
| 游戏文件夹（EFF）/ the game folder (EFF) | 用户点击安装后放入的 EFF 文件；`plugin\mods` 是 EFF 仓库的目标文件夹，每个 Mod 的 `state.ini` 保存它的参数；`plugin\eff.ini` 只在打开链接方式时改一项，改前备份。游戏自己的文件不改。EFF's files, put there on the user's click; `plugin\mods` is the target of an EFF repository, where each Mod's `state.ini` holds its values; in `plugin\eff.ini` one setting is changed when links are switched on, after a backup. The game's own files are left alone. | `EffInstaller`、`EffStateEngine`、`EffLinks` |
| 仓库旁的 `.imm-mod-update-backups` / beside a repository | 更新、替换或重新转换 Mod 时换下的旧版；5.2 起超过备份上限时删除最旧的，7 天内的除外。Older versions of Mods that were updated, replaced or converted again; since 5.2 the oldest go beyond the backup limit, except those of the last 7 days. | `ModUpdateReplacement`、`ModUpdateBackups` |
| 下载目标文件夹里的 `.imm-*.download`、`.imm-*.download.json` / in the folder of a download | 没下完的文件和缺少部分的记录（5.2）；重试时继续，取消、清除任务或满 7 天后删除。An unfinished file and the record of what is missing (5.2); used by the next try, removed when the task is cancelled or cleared, or after 7 days. | `ArchiveTransfer`、`UnfinishedDownload` |
| 目标 Mods 文件夹 / target Mods folder | 部署的 Mod（复制或目录联接）。Deployed Mods (copies or junctions). | `Core.Deployment` |
| Mod 文件夹 / Mod folders | `.imm_avatar.*` 头像、写入默认值时的 `.imm-persist-*.bak`、从 GameBanana 下载的预览图（`preview*.*`，先写临时文件再改名，不覆盖已有文件或 INI 引用的贴图）。Avatars, default-write backups, and previews from GameBanana (`preview*.*`, written to a temporary file and renamed, never over an existing file or a texture referenced by an INI file). | `CharacterFolderAvatars`、`ModPersistentPresetEngine`、`OnlineDownloadService` |

配置写入采用临时文件替换和轮换备份。外部网络只访问 GameBanana、米游社与 HoYoWiki、终末地官网、Google 翻译接口和 GitHub（本软件、EFF 和插件的发布页，以及插件列表）；请求都在 Core 的客户端里，只有点赞用的 GameBanana 网页由 WebView2 直接加载。插件自己下载它需要的程序，下载前先由管理器询问。
Configuration is written atomically with rotated backups. Network access is limited to GameBanana, the miHoYo wiki and HoYoWiki, the Endfield site, the Google translate endpoint and GitHub (the releases of this app, EFF and the plugins, and the plugin list); every request is made by a Core client, except the GameBanana page for likes, which WebView2 loads itself. A plugin downloads the programs it needs itself, after the manager has asked.

## 8. 关键流程 / Key flows

### 8.1 部署 Mod / Deploying a Mod

图：启用一个 Mod。Core 先检查冲突和同角色的选择规则，再在事务里备份、复制或建立联接；复制会留下复制记录，之后据此判断目标里的文件夹是不是本程序复制的。失败时回滚。
Diagram: enabling a Mod. Core checks conflicts and the per-character rule, then backs up and copies or links inside a transaction; a copy leaves a copy record, used later to tell whether a target folder was copied by the app. A failure rolls back.

```mermaid
sequenceDiagram
  participant W as Workspace page
  participant D as Core.Deployment
  participant T as Target folder
  participant S as beta-shell.json
  W->>D: enable Mod
  D->>D: conflicts and selection rule
  D->>T: back up, copy or link
  alt failure
    D->>T: roll back
  else copied
    D->>S: copy record
  end
  D-->>W: result
  W->>W: refresh overlay and lists
```

### 8.2 在线下载与安装 / Online download and install

图：在线页确认文件和目标文件夹后交给调度器排队；8 MB 以上的文件分段下载，停住或断开的连接在原处换新，没下完的部分留给下次重试（5.2）；下载完成后解压、安装到角色或分类文件夹并记录来源。选择“下载并转换为 EFF”时，再交给转换插件（8.9）。Mod 自己没有预览图时，再保存最多 8 张 GameBanana 展示图。任务日志让中断的下载可以重试。
Diagram: once the file and destination are confirmed, the Online page queues the task; a file of 8 MB or more comes in parts, a connection that stalls or breaks is replaced at the same place, and what is there is kept for the next try (5.2); after the download the archive is extracted, installed into the character or category folder, and its origin recorded. A Mod without its own preview gets up to 8 GameBanana screenshots. The task journal lets an interrupted download be retried. With Download and Convert to EFF the Mod then goes to the converter plugin (8.9).

```mermaid
sequenceDiagram
  participant P as Online page
  participant Q as Scheduler
  participant G as GameBanana
  participant X as Extractor
  participant R as Mod folder
  participant V as PluginService
  P->>Q: queue file and folder
  Q->>G: download, large files in parts
  opt a connection stalls or breaks
    Q->>G: a new one from the same place
  end
  G-->>Q: archive
  Q->>X: extract
  X->>R: install Mod folder
  P->>P: record origin, update task
  opt the Mod has no preview
    Q->>G: screenshots (up to 8)
    Q->>R: preview images
  end
  opt Download and Convert to EFF
    Q->>V: convert the Mod, see 8.9
  end
```

### 8.3 浮窗保存预设 / Overlay preset save

图：保存前先发 F10，让加载器把内存里的值写进 `d3dx_user.ini`；等文件变化并且两次读取相同后再读取。5 秒内没有变化时由用户决定读取现有文件还是取消。
Diagram: before saving, F10 makes the loader write its values to `d3dx_user.ini`; the app waits for the file to change and read the same twice. If nothing changes within five seconds, the user chooses between the existing file and cancelling.

```mermaid
sequenceDiagram
  participant O as Overlay
  participant MW as MainWindow
  participant G as Game and loader
  participant F as d3dx_user.ini
  O->>MW: Save preset
  MW->>G: F10 (SendInput)
  G->>F: write values
  MW->>F: wait until stable
  alt no change in 5 s
    MW->>O: ask: read existing or cancel
  end
  MW->>MW: capture values, save slot
  MW-->>O: status
```

### 8.4 浮窗切换状态槽位 / Overlay slot switch

图：热切换（实验）。写入前备份；发送 F10 的前后几秒把文件设为只读，防止加载器用内存里的旧值覆盖它。
Diagram: hot switching (experimental). The file is backed up first and kept read-only for a few seconds around F10, so the loader cannot overwrite it with its old in-memory values.

```mermaid
sequenceDiagram
  participant O as Overlay
  participant H as LoaderHotReload
  participant F as d3dx_user.ini
  participant G as Game and loader
  O->>H: switch to slot
  H->>F: back up, write values
  H->>F: set read-only
  H->>G: F10
  G->>F: reload values
  H->>F: restore attributes
  H-->>O: result
```

### 8.5 软件更新与回滚 / App update and rollback

图：主程序下载并校验更新包后启动更新器并退出；更新器备份、替换、检查版本，成功就启动新版，失败就从备份恢复。
Diagram: the app downloads and verifies the package, starts the updater and exits; the updater backs up, replaces and checks the version, then starts the new build or restores the backup.

```mermaid
sequenceDiagram
  participant A as App
  participant GH as GitHub Releases
  participant U as Updater
  participant D as Install folder
  A->>GH: latest release
  A->>GH: ZIP and SHA256SUMS.txt
  A->>A: verify SHA-256
  A->>U: start, then exit
  U->>D: back up to backups/updates
  U->>D: replace files
  alt version check fails
    U->>D: restore backup
  end
  U->>A: start the launcher
```

用户数据（`config.ini`、`beta-shell.json`、`cache/`、`backups/`、`snapshots/`、`diagnostics/`）不会被覆盖。更新器只删除它上一次装进来的文件（`.managed-files.txt`），所以 `character-references/` 这类运行后生成的文件夹也会保留。User data folders are never overwritten. The updater deletes only files it installed itself (`.managed-files.txt`), so folders created at run time such as `character-references/` stay too.

### 8.6 浮窗角色识别 / Overlay character recognition

图（框选区域的方式；终末地的队伍栏见第 5 节）：每隔 0.25 到 0.6 秒截一次框选区域，画面没变时不重复读字，能读到名字时按名字，否则和参考图比较；同一个结果连续 3 次才切换到这个角色的 Mod。显示哪个角色由 Core `CharacterFollowView` 决定（OV-07）：没有把握的画面不改变显示；锁定时识别继续，解锁后回到最近识别到的角色；手动选了别的角色的 Mod 会锁定。它只改变显示，不部署也不发送按键。区域连续约 3.5 秒全黑或纯色时，状态行说明原因（独占全屏截不到画面）。
Diagram (with a region; in Endfield the squad bar is looked at first, `SquadBar`): every 0.25 to 0.6 seconds the chosen region is captured, and one that did not change is not read again; a name that can be read in it decides, otherwise it is compared with the reference pictures. The same result three times in a row switches to that character's Mod. Core `CharacterFollowView` decides which character is shown (OV-07): uncertain frames change nothing, a locked view stays while recognition goes on and goes to the last recognised character when unlocked, and choosing a Mod of another character locks it. It changes only what is shown and never deploys or sends keys. About 3.5 seconds of black or flat frames make the status line explain why (an exclusive full-screen game cannot be captured).

```mermaid
sequenceDiagram
  participant F as CharacterFollow
  participant C as Capture
  participant M as ImageMatcher
  participant O as TextReader
  participant N as NameReader
  participant S as Overlay
  F->>C: region of the game window
  C-->>F: pixels (DXGI or screen DC)
  F->>M: compare with references
  alt 85 % and 3 % ahead
    M-->>F: character
  else no confident match
    F->>O: read text (Windows.Media.Ocr)
    O-->>N: words
    N-->>F: one character or none
  end
  F->>S: same character 3 times in a row
  alt not locked
    S->>S: show its Mod
  else locked
    S->>S: only the status line
  end
```

### 8.7 检查 Mod 更新 / Checking Mods for updates

图：已追踪的 Mod 每次最多 25 个一起查询，只取名字、更新时间、预览图和地址。遇到 429 在等待预算内只重试一次，否则停下剩余的批次；被截断时已查到的结果照常显示，但不记录这次检查的时间。离线测试样例模式（`IMM_ONLINE_FIXTURES`）仍然逐个查询。
Diagram: tracked Mods are queried up to 25 at a time for only their name, update time, preview and address. A 429 is retried once within the wait budget, otherwise the remaining batches stop; a check cut short still shows what it found but does not record its time. The offline sample mode (`IMM_ONLINE_FIXTURES`) still asks one Mod at a time.

```mermaid
sequenceDiagram
  participant U as Updates page
  participant T as ModTrackingService
  participant C as GameBananaUpdateChecker
  participant G as GameBanana
  U->>T: check tracked Mods
  T->>C: item ids
  loop up to 25 per request
    C->>G: Core/Item/Data
    G-->>C: name, mdate, preview, URL
  end
  opt rate limited (429)
    C->>G: one retry, then stop
  end
  C-->>T: results and failed ids
  T-->>U: new version, up to date or failed
```

### 8.8 EFF 的参数切换 / Switching values with EFF

图：EFF 重新读取时，对原来就有的 Mod 保留内存里的值，不看 `state.ini`。所以画面里的角色用按键换参数（`EffValueKeys`）：临时给 `mod.ini` 加上由 F24 设置全部参数的按键段，EFF 读取后发送 F24，等 EFF 把值写进 `state.ini`，再放回原来的 `mod.ini`。只改控制部分时 EFF 不重建模型，角色不会闪动或离开画面。角色不在画面里，或参数不能用按键设置时，仍要让 Mod 暂时不可见再放回来（给 `mod.ini` 改名，链接则给链接改名），EFF 会重建模型两次；每次等重建完成，并间隔 0.5 秒再发下一次按键。和 EFMI 的 F10 不同，EFF 会把结果写进 `eff_log.txt`，所以这里的“成功”是 EFF 自己的回答；20 秒内没有回答时会如实说明。
Diagram: on a reload EFF keeps the values it has in memory for a Mod that was there before, whatever `state.ini` says. The values of a character on the screen are therefore set by a key (`EffValueKeys`): for a moment `mod.ini` gets key sections that set all of them on F24, EFF reads it, F24 goes out, EFF saves the values to `state.ini`, and the Mod's own `mod.ini` returns. A change to the controls alone does not make EFF build the model again, so the character neither flickers nor leaves the picture. When the character is not on the screen, or a key cannot set the values, the Mod still goes out of sight and comes back (its `mod.ini`, or the link, renamed), and EFF builds the model twice; each time the app waits until that is done, and another 0.5 seconds before the next key. Unlike EFMI's F10, EFF writes the outcome to `eff_log.txt`, so a success here is EFF's own answer; without one in 20 seconds the app says so.

```mermaid
sequenceDiagram
  participant O as Overlay
  participant R as EffReload
  participant F as Mod folder
  participant E as EFF in the game
  O->>R: new values
  R->>F: mod.ini with keys for the values
  R->>E: reload key
  E-->>R: eff_log.txt
  R->>E: F24
  E->>F: state.ini
  R->>F: the Mod's own mod.ini again
  opt not on the screen, or no key can set the values
    R->>F: hide the Mod
    R->>E: reload key
    E-->>R: eff_log.txt
    R->>F: write state.ini, show it again
  end
  R->>E: reload key
  E-->>R: accepted or refused
  R-->>O: EFF's answer
```

### 8.9 用插件转换 Mod / Converting a Mod with a plugin

图：转换按顺序进行，一次一个。插件先回答能不能工作、需要下载什么，用户同意后才准备和转换；结果完整了才放进 EFF 仓库，原 Mod 不改，新 Mod 不启用。一个文件夹里有几个独立的 Mod 时，插件返回几个结果（5.1.1）。5.2 起，要用游戏显卡的转换会等游戏退出，途中启动游戏则停下、之后重新转换；重新转换旧版插件的结果时，新 Mod 先接过原来的编号、开关、保存的参数和图片，再备份旧版并替换，已启用的 Mod 等游戏退出后才替换。
Diagram: conversions run one after another. The plugin first says whether it can work and what it has to download, and prepares and converts only after the user agreed. A result enters the EFF repository once it is whole; the original stays as it is and the new Mod is not enabled. For a folder with several separate Mods the plugin returns several results (5.1.1). Since 5.2 a conversion that needs the game's graphics card waits until the game is closed, and one that is running when the game starts stops and begins again later; a result of an earlier plugin version that is converted again is replaced after the new one took over its id, switches, saved values and pictures and the old one was backed up, and a Mod in use is replaced only once the game is closed.

```mermaid
sequenceDiagram
  participant C as Convert page
  participant S as PluginService
  participant P as Plugin program
  participant T as Endfield Studio
  participant L as EFF repository
  C->>S: queue Mods
  S->>P: ask
  P-->>S: ready, or what to download
  opt something is missing
    S->>C: ask the user
    S->>P: prepare
  end
  opt the game runs and its graphics card is needed
    S->>S: wait until the game is closed
  end
  S->>P: run
  P->>T: convert
  T-->>P: EFF Mod and report
  P-->>S: progress, log, result
  alt a new Mod
    S->>L: move in, not enabled
  else an earlier result is renewed
    S->>L: take over switches and values, back up, replace
  end
  S-->>C: done, partly or failed
```

### 8.10 AI 工具的一次调用 / A call of the AI tools

图：AI 程序启动不带窗口的本程序，用 MCP 对话；每个调用经命名管道交给运行中的管理器。只读的调用直接回答，转换和修改要用户在窗口里同意。
Diagram: the AI program starts this one without a window and talks MCP; every call goes through a named pipe to the running manager. Calls that only read are answered at once; converting and changing wait for the user's approval in the window.

```mermaid
sequenceDiagram
  participant A as AI program
  participant V as App, no window
  participant M as Running manager
  actor U as User
  A->>V: tool call (MCP)
  V->>M: named pipe
  alt reads only
    M-->>V: state, error or settings
  else converts or changes
    M->>U: ask in the window
    U-->>M: allow or refuse
    M->>M: back up, then do it
    M-->>V: result
  end
  V-->>A: answer
```

## 9. 构建、测试与发布 / Build, test and release

| 步骤 / Step | 入口 / Entry |
| --- | --- |
| 本地构建 / Local build | `scripts\build_winui.bat`（输出到 `dist/` / outputs to `dist/`） |
| 代码风格 / Code style | `scripts\check-code-style.ps1` |
| 完整验证 / Full verification | `scripts\test-all.ps1`：四个单元测试套件与覆盖率门槛、WinUI x64 Release 构建、启动器与更新器编译、组装 `ReleaseSource` 与验证包。Four unit suites with coverage gates, WinUI x64 Release build, launcher and updater, staged release source and verification package. |
| 界面测试 / UI tests | `scripts\test-ui.ps1 -Application <ReleaseSource>`：在 `test-all.ps1` 之后启动构建好的程序，用 FlaUI 检查首次安装、各页面、对话框、浮窗等；CI 在 `test-all` 之后运行。Starts the built app and checks it with FlaUI; CI runs it after test-all. |
| 正式版打包 / Stable package | `scripts\package-stable-release.ps1`：写入 `PACKAGE-INFO.json`（版本、源码提交、程序集哈希、测试结果）；`-ForGitHubRelease` 要求干净源码和对应 CI。Writes `PACKAGE-INFO.json`; `-ForGitHubRelease` requires clean source and its CI run. |
| 安装版 / Installer | `scripts\package-installer.ps1` 用 `installer\IntegratedModManager.iss`（Inno Setup 7）从发布 ZIP 生成按用户安装的 `Integrated_Mod_Manager-Setup-vX.Y.Z.exe`，`scripts\test-installer.ps1` 静默检查安装、重装和卸载。包内只带“开始使用”、LICENSING.md 和当前发布说明（`scripts\package-docs.ps1`）。Builds the per-user installer from the release ZIP and checks it; the package ships only the start guide, LICENSING.md and the current release notes. |
| 发布说明 / Release notes | `scripts\new-release-notes.ps1`：从 `docs/releases/v<版本>.md` 生成 Release 正文，相对链接指向该标签。Builds the release body from `docs/releases/v<version>.md`. |
| 升级演练 / Upgrade rehearsal | `scripts\test-preview-upgrade.ps1`：用上一版公开安装包自带的更新器升级隔离副本，再回滚（路径用绝对路径）。The previous public package's updater upgrades an isolated copy and rolls it back. |
| 测试夹具 / Fixtures | `scripts\new-*-fixture.ps1`、`scripts\fake-3dmigoto-loader.ps1`（模拟加载器）、`tools/online-fixtures`（在线样例）、`tools/ui-baseline`（截图基线）。Fixture scripts, a simulated loader, online samples, screenshot baselines. |

### 9.1 工作流 / Workflows

| 工作流 / Workflow | 何时 / When | 做什么 / What |
| --- | --- | --- |
| `build-and-test.yml` | 推送到 `main` 和 PR（只改文档时跳过），其他分支可手动运行 / pushes to `main` and PRs (not for docs-only changes); other branches by hand | 代码风格、`test-all`、各语言文案统计、开发者工具打包，上传验证包；界面测试在 PR 上只跑冒烟测试，在 `main` 和手动运行时按类分到五台机器全部运行。Style, test-all, UI text report, developer tools, verified package; UI smoke tests on a PR, all UI tests split by class over five runners on `main` and by hand. |
| `release.yml` | 推送 `vX.Y.Z` 标签；修改发布脚本或版本号的 PR / a version tag; PRs touching release scripts or the version | 见下图；标签运行全部界面测试；PR 只演练，不建 Release，界面测试只跑两项。See below; a tag runs every UI test; a PR only rehearses, with two UI tests. |
| `discord-release.yml` | Release 发布时 / a release is published | 把中英文发布说明发到 Discord。Posts the bilingual notes to Discord. |
| `online-sources.yml` | 每天 / daily | `tests/Online.Tests` 用 Core 客户端检查真实网站是否变了。Checks the live sites with the Core clients. |
| `codeql.yml` | PR（只改文档时跳过）、`main`、每周 / PRs (not docs-only), `main`, weekly | CodeQL 安全分析。Security analysis. |

图：发布流程。推送标签后 `release.yml` 在干净的 Windows 机器上测试、打包、演练升级与回滚、运行界面测试，然后建一个草稿 Release 并重新下载核对哈希；维护者检查后手动发布，发布会触发 `discord-release.yml`。
Diagram: the release pipeline. After a tag is pushed, `release.yml` tests, packages, rehearses the upgrade and rollback and runs the UI tests on a clean Windows runner, then creates a draft release and re-downloads it to check the hash; the maintainer reviews and publishes it, which triggers `discord-release.yml`.

```mermaid
sequenceDiagram
  actor M as Maintainer
  participant GH as GitHub
  participant R as release.yml
  participant D as discord-release.yml
  M->>GH: push tag vX.Y.Z
  GH->>R: run
  R->>R: style, test-all, package
  R->>R: upgrade and roll back
  R->>R: UI tests, notes, attestation
  R->>GH: draft release
  R->>GH: re-download, check SHA-256
  M->>GH: review and publish
  GH->>D: published
  D->>D: post notes to Discord
```

验证记录在 [`docs/verification`](../verification/)。Records are in `docs/verification`.

## 10. 约定 / Conventions

- 不需要控件的逻辑放进 Core 并写单元测试；窗口和页面只负责调用、显示和本地化。
  Logic that needs no controls goes into Core with unit tests; the window and pages call it, display results and localize them.
- 界面文案放在 `Strings/<语言>.json`，代码用 `T("功能.名称", 值…)` 读取；要保存下来、切换语言后重新显示的状态用 `M("功能.名称", 值…)` 生成 `UiMessage`。`UiTextResourceTests` 检查键与参数个数。键只新增不改名，不用的键在同一分支删除；新文字同时写中文、英文和俄语。
  UI text lives in `Strings/<language>.json` and is read with `T(...)`; a status kept across a language switch is a `UiMessage` from `M(...)`. `UiTextResourceTests` checks keys and placeholders. Keys are added, never renamed; unused keys are removed in the same branch; new text goes into Chinese, English and Russian.
- **添加一种语言**：复制 `en-US.json` 为 `<代码>.json`，翻译，并把 `Language.Name` 改成该语言自己的名称；它会自动出现在“设置 → 语言”里，没翻译的键显示英文。
  **Adding a language:** copy `en-US.json` to `<code>.json`, translate it and set `Language.Name`; it appears in Settings → Language, and missing keys show English.
- Core 用 `ErrorTags` 给异常附加错误类型，界面按类型映射提示文字，不匹配异常消息。
  Core tags exceptions with a kind through `ErrorTags`; the UI maps kinds to messages instead of matching text.
- 路径包含判断统一用 `PathSafety`；目录遍历、复制、删除用不跟随链接的 `SafeDirectoryTree`。
  Path containment uses `PathSafety`; tree walks, copies and deletes use the link-safe `SafeDirectoryTree`.
- 写入用户文件前先备份，失败时还原；不修改游戏自己的文件，不读写游戏内存。EFF 只在用户点击安装时放进游戏文件夹。
  Back up user files before writing and restore on failure; never modify the game's own files or its memory. EFF goes into the game folder only when the user clicks to install it.
- 插件是单独的程序：不加载进本程序，只通过命令行参数和逐行 JSON 往来；第三方工具由用户同意后从作者的发布页下载，不打包、不转发，并写明作者、地址和许可证。
  Plugins are programs of their own: never loaded into the app, they talk through command-line arguments and one JSON answer a line. Third-party tools are downloaded from their authors' releases after the user agreed, never bundled or re-hosted, and named with author, address and licence.
- PowerShell 脚本含中文时保存为带 BOM 的 UTF-8，Windows PowerShell 5.1 才能正确读取。
  PowerShell scripts containing Chinese are saved as UTF-8 with BOM so Windows PowerShell 5.1 reads them correctly.
- 文档里的 Mermaid 图：短节点名、短标签，长标签用 `<br/>` 换行，标签只用一种语言；优先 `flowchart TB` 和子图；只用 flowchart、sequenceDiagram、stateDiagram-v2 的基本写法，GitHub 才能完整显示。
  Mermaid diagrams in the docs: short node ids and labels, `<br/>` for line breaks, one language per label; prefer `flowchart TB` and subgraphs; use only basic flowchart, sequenceDiagram and stateDiagram-v2 so GitHub renders them in full.

## 11. 许可证边界 / Licensing boundary

仓库中的文件按 MIT 授权，`src/IntegratedModManager.EndfieldLaunch/` 除外，它是 AGPL-3.0-only（源自 EndfieldBridge、endfield-nolauncher 和 Better-Endfield）。由于主程序包含该组件，v4.3.0 起的发布包整体按 AGPL-3.0-only 分发。EFF、Endfield Studio 和 Blender 不在发布包里，由用户同意后从各自作者处下载，按它们自己的许可证使用。详见 [LICENSING.md](../LICENSING.md)。
Repository files are MIT except `src/IntegratedModManager.EndfieldLaunch/`, which is AGPL-3.0-only. Because the application includes it, release packages from v4.3.0 on are distributed as a whole under AGPL-3.0-only. EFF, Endfield Studio and Blender are not in the packages; they are downloaded from their authors after the user agreed and keep their own licences. See LICENSING.md.
