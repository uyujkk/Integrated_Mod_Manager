# Testing / 测试说明

[English README](../../README.md) · [中文首页](../README.zh-CN.md) · [软件结构 / Software structure](./Software-Structure.md) · [v5.2.0 verification / 验证记录](../verification/v5.2.0.md)

Updated for 5.2.0 (2026-12-31). 按 5.2.0 更新。

## One entry point / 统一入口

Requires Windows, .NET SDK 8 and Visual Studio 2022/Build Tools with Windows application build tools. Local development and CI use the same command.
需要 Windows、.NET SDK 8 和 Windows 应用构建工具。本地与 CI 使用同一入口。

```powershell
./scripts/test-all.ps1 -ArtifactsDirectory artifacts/my-verification
./scripts/test-all.ps1 -SkipBuild -ArtifactsDirectory artifacts/my-tests
```

Use a new repository-local output directory: the script clears that directory. Never use user-data or running-app directories.
建议每次使用新的仓库内输出目录，脚本会清理该目录；不能指向用户数据或运行中的测试应用。

CI runs on every branch push (documentation-only pushes are skipped) and on pull requests to `main`.
CI 在每个分支推送时运行（只改文档的推送除外），指向 `main` 的 PR 也会运行。

## GitHub Actions

| Workflow | When / 何时运行 | What / 做什么 |
| --- | --- | --- |
| `build-and-test.yml` | Pushes to `main` and PRs, not for docs-only changes; run it by hand for a branch without a PR / 推送到 `main` 和 PR，只改文档时跳过；没有 PR 的分支可手动运行 | Code style, `test-all`, a table of UI text by language in the job summary, the verified package as an artifact, then the UI tests: on a PR only the smoke tests (`SmokeTests`, `PageHostTests`) on one runner; on `main` and in a run by hand all of them, split by class over five runners. To run all of them for a PR, run the workflow by hand on its branch / 代码风格、`test-all`、作业摘要里的各语言文案统计，上传已验证的包，然后运行界面测试：PR 只在一台机器上跑冒烟测试（`SmokeTests`、`PageHostTests`）；`main` 和手动运行跑全部界面测试，按类分到五台机器并行，每台 10 到 14 分钟，上限 25 分钟。要给 PR 跑全部界面测试，在它的分支上手动运行这个工作流 |
| `release.yml` | A pushed tag `vX.Y.Z`; a PR that changes the release scripts, `test-ui.ps1`, the version or `docs/releases` / 推送 `vX.Y.Z` 标签；修改发布脚本、`test-ui.ps1`、版本号或 `docs/releases` 的 PR | Tests, `package-stable-release.ps1` with this run as the CI link, upgrade and rollback from the previous published release, the per-user installer built from that package with a pinned Inno Setup 7 (`package-installer.ps1`) and installed, refused under Program Files, reinstalled and uninstalled silently (`test-installer.ps1`), all UI tests, a build provenance attestation, then a **draft** release with the notes from `docs/releases/vX.Y.Z.md`, re-downloaded and hash-checked. A PR runs the same steps for the current version without the attestation or a release, and only the two `LauncherTests` UI tests (the same PR runs the UI smoke tests in `build-and-test.yml`; all of them run on `main` after the merge and for every tag). / 测试、以本次运行为 CI 链接打包、从上一个已发布版本升级并回退、用固定版本的 Inno Setup 7 从同一个包生成按用户安装的安装版（`package-installer.ps1`）并静默安装、拒绝装进 Program Files、重装和卸载（`test-installer.ps1`）、全部界面测试、构建来源证明，然后用 `docs/releases/vX.Y.Z.md` 创建**草稿** Release，重新下载核对哈希。PR 只演练同样的步骤，不生成证明也不建 Release，界面测试只跑 `LauncherTests` 的两项（同一个 PR 在 `build-and-test.yml` 里跑界面冒烟测试；全部界面测试在合并进 `main` 后和每次打标签时运行）。 |
| `discord-release.yml` | A release is published / Release 发布时 | Posts the bilingual release notes to the Discord server (`.github/scripts/notify-discord-release.mjs`). / 把中英文发布说明发到 Discord 服务器。 |
| `online-sources.yml` | Daily and on demand / 每天一次，也可手动 | `tests/Online.Tests` asks the miHoYo wiki, HoYoWiki, the Endfield site and GameBanana what the app asks, with the Core clients. A failure means a site changed or is down. / 用 Core 客户端请求米游社 Wiki、HoYoWiki、终末地官网和 GameBanana；失败说明网站变了或暂时不可用。 |
| `codeql.yml` | PRs, `main`, weekly / PR、`main`、每周 | CodeQL security analysis of the C# sources without a build; results under Security → Code scanning. / 不构建直接分析 C# 源码，结果在 Security → Code scanning。 |
| `dependabot.yml` | Weekly / 每周 | Grouped pull requests for minor and patch NuGet updates and for GitHub Actions; major NuGet updates are left for a deliberate upgrade. / 合并的 NuGet 小版本更新与 Actions 更新 PR；NuGet 大版本升级另行安排。 |

To release: merge the version PR, then push the tag. Review and publish the draft the workflow creates; code signing is not set up yet.
发布方式：合并版本 PR 后推送标签，检查工作流生成的草稿后手动发布。代码签名尚未接入。

```powershell
git tag vX.Y.Z
git push origin vX.Y.Z
```

The whole pipeline is drawn in [Software Structure §9.1](./Software-Structure.md#91-工作流--workflows). 完整流程图见软件结构 9.1 节。

## Developer Tools / 开发者工具

```powershell
./scripts/build-developer-tools.ps1
./scripts/package-developer-tools.ps1 -OutputDirectory artifacts/developer-tools
```

`tools/DeveloperTools` is built and packaged in `build-and-test.yml` and, for releases from 4.8.3 on, in `release.yml`, which adds `Integrated_Mod_Manager_Developer_Tools-vX.Y.Z.zip` to the draft as a separate asset. The package script checks that the tools' version matches the app's, that every file is inside a `DeveloperTools` folder, and that no app files or debug symbols are included. Its logic lives in Core's `DeveloperTools` folder and is tested in `Core.Tests/DeveloperTools`; `ApplicationUpdateClientTests` checks that the updater never picks the tools' ZIP. Run the tools on synthetic data with `--root <folder> --page <name> --language <code> --theme light|dark`.
开发者工具在 `build-and-test.yml` 中构建打包，从 4.8.3 起 `release.yml` 也会把它作为单独的附件加到草稿 Release。打包脚本检查版本与主程序一致、所有文件都在 `DeveloperTools` 文件夹里、不含主程序文件和调试符号。逻辑在 Core 的 `DeveloperTools` 目录，测试在 `Core.Tests/DeveloperTools`；`ApplicationUpdateClientTests` 检查更新器不会选中开发者工具的压缩包。

## Code style / 代码风格

```powershell
./scripts/check-code-style.ps1
```

Builds every project with the `.editorconfig` rules enabled (for example IDE0005, unnecessary `using`) and fails on any finding. Shared compiler settings live in `Directory.Build.props`. CI runs this before `test-all`; locally, run it before `test-all` too, because its rebuild cleans the shared intermediate files.
按 `.editorconfig` 规则（例如 IDE0005 多余的 `using`）编译所有项目，有任何问题即失败。公共编译设置在 `Directory.Build.props`。CI 在 `test-all` 之前运行它；本地也请先运行它再运行 `test-all`，因为它的重新生成会清理共享的中间文件。

## UI automation / 界面自动化测试

```powershell
./scripts/test-all.ps1
./scripts/test-ui.ps1
./scripts/test-ui.ps1 -Filter "FullyQualifiedName~Overlay"
```

`tests/UI.Tests` drives the built application through Windows UI Automation (FlaUI). Each test copies the runtime that `test-all` staged in `artifacts/verification/ReleaseSource` (or `-Application <folder>`) and the synthetic `tests/TestData` into a temporary folder, starts it, and checks windows, the saved configuration and the error logs. Tests run one at a time and press a global hotkey, so use an unlocked desktop and leave the mouse and keyboard alone. They are not part of `test-all`; CI runs them after `test-all`, in `build-and-test.yml` (split by class over five runners; part 5 takes every class the others do not name, so move some out when it comes near the limit of 25 minutes) and in `release.yml`. `test-ui.ps1` writes `artifacts\ui-test-results\ui-tests.trx` and fails when no test ran, so a misspelt `-Filter` does not pass. There are about 225 test methods in 50 files, which make 263 tests, among them `SmokeTests` (first install, every page, settings, updates, shortcuts and the overlay), `OverlayTests` (height, target window and send switch, ⋯ menu, place after a restart, status icon), `OnlineTests` (sample mode), `GameBananaPageTests`, `PageHostTests`, `SettingsLayoutTests`, `SettingsPersistenceTests`, `WorkspaceLayoutTests`, `DiscoverabilityTests` (feature search, "First steps" card, page hints, help), `WhatsNewTests`, `DialogTests`, `DeleteSafetyTests`, `CopyOwnershipTests`, `CharacterRenameTests`, `EffRepositoryTests` and `PluginTests` (plugins, conversion, renewing and storage). `OverlaySamples` adds synthetic copy records and state slots so the test Mods count as enabled. A lookup that times out saves `screenshots\NotFound-*.png` beside the test output, which CI keeps with the results. Controls built in code carry an `AutomationProperties.AutomationId`; give new ones an id too, so tests do not depend on the display language.
`tests/UI.Tests` 通过 Windows UI Automation（FlaUI）操作已构建的程序。每个测试把 `test-all` 在 `artifacts/verification/ReleaseSource` 生成的运行文件（或 `-Application <文件夹>`）和合成数据 `tests/TestData` 复制到临时目录后启动，检查窗口、保存的配置和错误日志。测试逐个运行并会按全局快捷键，请在解锁的桌面上运行，期间不要操作鼠标键盘。它不属于 `test-all`，CI 会在 `test-all` 之后运行（`build-and-test.yml` 里按类分到五台机器，第 5 部分包含其他部分没列出的所有类，接近 25 分钟上限时要移出一些；以及 `release.yml`）。`test-ui.ps1` 会写出 `artifacts\ui-test-results\ui-tests.trx`，一个测试也没跑时报错，写错的 `-Filter` 不会悄悄通过。共 50 个文件、约 225 个测试方法（263 项测试），包括：首次安装、各页面、设置、更新、快捷键与浮窗（高度、目标窗口和发送开关、⋯ 菜单、重启后的位置、状态图标）、在线样例模式、GameBanana 网页、页面宿主、设置页布局与保存、工作区布局、入门提示、新功能、对话框、删除安全、复制记录、角色重命名、EFF 仓库，以及插件、转换、批量替换和存储空间。`OverlaySamples` 加入合成的复制记录和状态槽位，让测试 Mod 算作已启用。查找元素超时会在测试输出旁保存 `screenshots\NotFound-*.png`，CI 会和测试结果一起保留。代码里创建的控件设有 `AutomationProperties.AutomationId`；新增控件也请设置，测试就不依赖界面语言。

### Online samples: `IMM_ONLINE_FIXTURES` / 在线样例：`IMM_ONLINE_FIXTURES`

For screenshots and UI tests only. When the environment variable `IMM_ONLINE_FIXTURES` names a folder, the app answers every online request from the synthetic samples listed in that folder's `fixtures.json` (longest matching URL prefix) and sends nothing to the network; a request without a sample fails and is logged to `app-errors.log` as "Online test fixture mode (测试样例模式)". The folder is only read. Without the variable the app uses its normal HTTP client, with the same requests, frequency and caching as before (`OnlineHttpClientFactory`, unit tested). The samples in `tests/TestData/OnlineFixtures` are made up — names, numbers and placeholder images; since issue #129 they also have the sample game's top-level categories (Skins, UI, Other/Misc), Mods outside the characters and lists sorted by the site — and are regenerated with `python tools/online-fixtures/make_fixtures.py tests/TestData/OnlineFixtures`. Never point the variable at real data or use it outside tests.

只供截图和界面测试使用。环境变量 `IMM_ONLINE_FIXTURES` 指向一个文件夹时，程序的所有在线请求都由该文件夹 `fixtures.json` 里列出的合成样例应答（按 URL 前缀最长匹配），一个请求也不会发到网上；样例里没有的请求一律失败，并在 `app-errors.log` 记为“Online test fixture mode（测试样例模式）”。文件夹只读，不写入也不删除。不设置这个变量时，程序用原来的 HTTP 客户端，请求内容、频率和缓存规则都不变（`OnlineHttpClientFactory`，有单元测试）。`tests/TestData/OnlineFixtures` 里的样例全部是编造的名称、数字和生成的占位图（#129 起还包括样例游戏的一级分类 Skins、UI、Other/Misc，角色以外的 Mod，以及由网站排序的列表），用 `python tools/online-fixtures/make_fixtures.py tests/TestData/OnlineFixtures` 重新生成。不要指向真实数据，也不要在测试以外使用。

## Test projects / 测试项目

`test-all` runs the four unit suites; `Online.Tests` runs daily against the live sites; `UI.Tests` runs after `test-all`; `Performance` is run by hand. The project graph is in [Software Structure §3.2](./Software-Structure.md#32-测试与工具--tests-and-tools).
`test-all` 运行四组单元测试；`Online.Tests` 每天检查真实网站；`UI.Tests` 在 `test-all` 之后运行；`Performance` 手动运行。项目关系图见软件结构 3.2 节。

| Project | Scope / 范围 |
| --- | --- |
| tests/Core.Tests | Paths, presets/bundles, archive safety, scanning, downloads, metadata, adapters, layouts (including the overlay's placement), the embedded GameBanana page's address rules / 路径、预设与组合包、解压安全、扫描、下载、元数据、适配器及布局（含浮窗位置），以及内嵌 GameBanana 网页的地址规则 |
| tests/DataStore.Tests | Actual isolated SQLite cache/index transactions / 真实隔离 SQLite 缓存与索引事务 |
| tests/UpdateAgent.Tests | Checksums, downloads, extraction, configuration preservation and rollback / 校验、下载、解压、配置保留与回滚 |
| tests/EndfieldLaunch.Tests | Isolated launch, configuration and lifecycle tests / 隔离启动、配置和生命周期测试 |
| tests/Online.Tests | The live sites, asked with the Core clients (`online-sources.yml`, not in `test-all`) / 用 Core 客户端请求真实网站（不在 `test-all` 里） |
| tests/UI.Tests | The built app through UI Automation, see above / 通过界面自动化操作构建好的程序，见上文 |
| tests/Performance | Repository and shortcut benchmarks, by hand / 仓库和快捷键基准，手动运行 |

Shared references live in `tests/TestDependencies.props`. Each suite remains independent; safety cases are retained. Developer-only fixtures/harnesses are excluded from release payloads.
依赖统一放在 `tests/TestDependencies.props`，保留四组独立测试和安全用例。开发测试数据及基准工具不随主程序发布。

| Assembly | Line minimum | Branch minimum |
| --- | ---: | ---: |
| Core | 90% | 85% |
| Data | 70% | 60% |
| UpdateAgent.Core | 60% | 55% |
| EndfieldLaunch | 75% | 65% |

Coverage selects each named assembly, not aggregate coverage. Four script self-checks cover missing/duplicate assemblies and misleading aggregates. Full verification also builds WinUI x64 and all four EXEs, checks versions, and validates the minimal ZIP. TRX, coverage and build/package outputs go under the selected directory.
覆盖率按程序集计算，四项脚本自测验证缺失、重复及汇总值干扰。完整验证另包含 WinUI x64、四个 EXE、版本一致性和精简 ZIP；结果位于所选输出目录。

## Release and native checks / 发布与窗口检查

Package only clean runtime files and user guides with `scripts/package-release.ps1`. Which files count as user state is defined once in `scripts/release-file-policy.ps1`; `test-all` uses the same rule when it stages `ReleaseSource`, and starts from an empty folder each time. Check the managed manifest, exact ZIP/SHA-256 sidecar pairing, versions and exclusion of settings, caches, test Mods and logs. Keep Developer Tools separate. Verify public metadata and downloaded hashes after publication.
只从干净运行目录打包，核对受管清单、精确同名校验附件、EXE 版本及用户数据排除；开发者工具独立。哪些文件属于用户数据统一定义在 `scripts/release-file-policy.ps1`，`test-all` 准备 `ReleaseSource` 时也用同一规则，并且每次都从空目录开始。发布后核对公开下载与哈希。

Native windows, live websites, DPI, real games and actual user-installation upgrades are distinct checks, not proved by unit tests. Use isolated data and the [regression checklist](./Regression-Checklist.md). Historical journals remain in verification, including [opt11](../verification/combined-regression-opt11-20261007.md); this guide no longer repeats their running totals.
实际窗口、网站、DPI、真实游戏和用户安装目录升级分别验证，不能用单测代替。使用隔离数据和回归清单。阶段日志保留在验证目录，本页不再重复流水账。

## Shortcut performance / 快捷键性能

`tests/Performance/ShortcutUiBenchmark.cs` is compiled into a separate WinUI test build only with `ImmShortcutBenchmark=true`. It generates 100/200/300-binding fixtures, measures INI scanning, button creation, actual layout, overlay opening and status updates, and checks deployment replacement and stale-action removal. `LoaderFlushReceiver.cs` is a standalone synthetic F10 target compiled with the .NET Framework compiler and `IMM_FLUSH_RECEIVER`. Normal release builds include neither test entry point. Record foreground/input failures separately from the synthetic flush/capture contract; this never proves real-game input.

快捷键基准只在专用构建中运行；正常包不包含测试入口。Windows 拒绝前台切换时应记录真实按键验证未完成，不能把模拟写文件当成游戏响应。`scripts/test-preview-upgrade.ps1` 可用旧公开包的更新器，在新隔离目录验证升级、旧业务字段保留和副本回退。
