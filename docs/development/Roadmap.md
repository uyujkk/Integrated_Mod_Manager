# 后续路线图 / Roadmap

正文整理于 2026-11-04，基于 v4.7.3 发布后的 main（`5dfe728`）；之后的进展见“未完成内容”里按日期的补记，最近一次是 2026-12-31。本文把此前分散的计划和遗留项整合到一处，是规划，不是已实现功能。工作量为粗估：S ≈ 1–2 天，M ≈ 3–5 天，L ≈ 2 周以上。

Written 2026-11-04 against main after the v4.7.3 release (`5dfe728`); later progress is in the dated notes under Open work, the latest of 2026-12-31. This brings the earlier plans and leftovers into one place. It is a plan, not shipped features. Effort is a rough guess: S ≈ 1–2 days, M ≈ 3–5 days, L ≈ 2+ weeks.

## 总览 / Overview

版本号只是建议分组，发布时间和范围由维护者决定。

| 阶段 | 内容 | 工作量 | 依赖 |
| --- | --- | --- | --- |
| **A. 真实环境核对** | 真实游戏里的 F10、按键发送、变体导入、默认槽位，以及 4.7 新功能的实机确认（见回归清单） | S | 需要真实游戏和维护者配合 |
| **B. 浮窗** | 已发布于 4.7.0：底板和文字阴影、预设截图、鼠标穿透、紧凑布局、外观预设、自动对比度。4.8.2：浮窗重新设计（#134：标题栏和状态圆点、浮窗内选择目标窗口和发送开关、键帽、高度跟随内容、按显示器记住位置和贴边、⋯ 菜单、跟随应用主题、状态图标）。剩余：背景模式（透明/模糊/实色）、待生效队列 | M | 待生效队列依赖 A 的 F10 核对 |
| **C. 功能** | 已发布于 4.7.0：批量操作（含导出组合包）、瞬态变量过滤、方案分享、自动保存间隔。剩余：C2 截图第二阶段（WGC 暂缓）、Mod 列表多选 | M | 无 |
| **D. 工程清理** | 已全部完成（#69–#80）：语言文件合并、快捷键页 ViewModel、`async void`、空 `catch`、界面改回 XAML、在线层移到 Core、界面自动化测试 | — | — |
| **F. 测试整合与兼容** | 整合压缩测试；补配置和格式的兼容测试；明确支持范围 | M–L | 建议排在 B 之前，详见 F 节 |
| **G. 适配其他游戏** | 按系统语言选界面语言（G1 已实现）；首次安装弹窗选择默认仓库预设（G2 已实现）；其他游戏通过 XXMI 一键启动（G3 部分实现） | M | G3 需要实机核对；建议在面向其他游戏发布前完成 |
| **H. 多语言** | 已发布于 4.7.3：界面语言改为文件（#86）、俄语界面与布局修复（#91）。剩余：母语者审校、俄语下未检查的界面 | S | 审校需要俄语使用者配合 |
| **I. 发布与分发** | 已完成：.NET 8 更新器（4.7.1）、GitHub Actions 发布流程、CodeQL、Dependabot、CI 里的界面测试（#87）。剩余：代码签名、GameBanana 申诉 | S–M | 签名取决于签名服务的申请结果 |
| **J. 界面结构拆分** | **已完成**：J0–J8 和收尾前三步随 4.8.0 发布，收尾步骤 4–8（#141–#149，服务层、Mod 工作区和在线页按需创建）随 4.8.3 发布；现在的结构见[软件结构](./Software-Structure.md)。原计划：把 67 个 partial 文件的 `MainWindow` 拆成六个页面加服务层，继续用 WinUI 3，外观不变（设置页改用 `SettingsCard`）。见[界面结构拆分计划](./UI-Structure-Plan.md)。拆分之后的逐页外观改进另见[界面外观优化方案](./UI-Fluent-Design-Plan.md)（新增 J1T 设计令牌、J1N 外壳和几个 `-b` PR，与结构移动分开提交，约多 4–6 周） | L（约 5–7 周，分 9 个 PR） | 无；拆分期间新功能尽量做在已拆出的页面 |
| **搁置** | #15 原生闪退（等转储）、C3 终末地修复器集成（#8）、#9 角色定向修复（等 #8）、E Linux 尝试 | — | 见下 |

## 未完成内容 / Open work（2026-11-04 整理）

已发布：v4.7.0（2026-11-03，#61–#80：B1–B3 除背景模式、C1、C4–C6、D 全部、F3 的配置兼容、G1–G3）；v4.7.1（#82，更新器改用 .NET 8，不再被误报）；v4.7.2（#84，在线角色列表超时重试）；v4.7.3（2026-11-04，#86、#91，俄语界面）。此后合并：#93（ZIP 解压处就地检查路径，关闭 CodeQL zip slip 告警）。

2026-11-16 补记：v4.8.0（2026-11-10，阶段 J 界面重新设计和五个数据安全修复）、v4.8.1（在线分类、跨页排序、窗口修复）已发布；v4.8.2 正在准备，包含 #131（发布说明同步到 Discord，仅 CI）、#132（在管理器里打开 GameBanana 页面点赞，设置里可清除登录）、#133（README 下载量徽标）、#134（浮窗重新设计）、#135（“新功能”和更新说明里的 Discord 按钮、设置页分组不再跳动、切页更快）。下表其余各行仍按 2026-11-04 的整理。

2026-11-22 补记：v4.8.2（2026-11-16）已发布；v4.8.3 正在准备，包含 #137（软件结构文档和结构图）、#139（开发者工具重新制作，随发布单独提供，可从设置和命令面板打开）、#141–#149（阶段 J 收尾步骤 4–8：安装、下载、追踪、状态槽位、预设图片、组合预设、工作区、配置文件、启动器、快捷键和浮窗、软件更新、托盘和命令面板拆成服务；Mod 工作区和在线页改为第一次打开时才创建）。

2026-11-24 补记：v4.8.3（2026-11-23）已发布；v4.8.4 正在准备，包含 #151（在线页的筛选标签行、写明用途的按钮、子分类标签和窄窗口下的分类下拉菜单）。高对比度和俄语下的在线页还没有截图检查。

2026-12-17 补记：v4.9.0（2026-12-14）已发布；v4.9.1 正在准备，是重要安全更新，没有新功能：修复 4.9.0 核心审查和外部审查发现的删除、撤销、组合恢复、设置保存和应用更新问题（#190–#198、#200–#204），以及拉取请求只跑界面冒烟测试（#199）。外部审查提到的三项 P2（设置保存失败时删掉组合预览图、同一仓库换路径别名后沿用旧归属、恢复 `d3dx_user.ini` 时覆盖加载器刚写的值）留到下一版。

2026-12-27 补记：v5.0.0（2026-12-25）已发布；v5.1.0（2026-12-28）已发布，主要内容是终末地 EFF 仓库、插件页和 EFMI Mod 转 EFF；v5.1.1 修复新角色文件夹的问题。

2026-12-31 补记：v5.2.0（2026-12-30）已发布，主要内容是一键下载并转换、批量重新转换、分段下载与断点续传、存储空间，以及切换 EFF 预设时不再重建模型；插件 0.4.0 同日发布。发布后修正了一项在较慢的测试机上会失败的界面测试（#312），`main` 的全部界面测试改为分五台机器运行（#313）。剩余：物理效果等待 [EFF #40](https://github.com/ssice-a/EFF/issues/40)；批量重新转换并替换的 Mod 还没有进游戏看过，见[回归检查清单](./Regression-Checklist.md)；切换仓库后，仓库页顶部的仓库名和“EFF / EFMI”菜单不刷新（重拍截图时发现，重启后正常），已在 v5.2.1 修复。v5.2.1 正在准备，还包括 EFF 仓库下载 EFMI Mod 时自动转换，以及更柔和的页面和导航动画。同日用公开的 5.2.0 正式包重拍了全部截图，并补上 5.1 和 5.2 新增的页面。

2026-12-24 补记：v4.9.1（2026-12-17）已发布；v5.0.0 正在准备，主要内容是在游戏里换 Mod（浮窗看板 OV-01…OV-38：三页浮窗、选择轮盘、自动刷新、搭配、随机换装、四种风格）。真实游戏只在终末地的目录联接部署下试过；复制部署、其他游戏和文件被占用的情况还要核对（#226）。上面三项 P2 已修，随这一版发布。删除配置方案、清除预设或穿搭的预览图时，设置保存成功后才删图片，保存失败就撤回并提示；同一个部署文件夹不论经由哪条路径（例如目录链接）访问，都只按最新的一条归属记录判断；恢复 `d3dx_user.ini` 时，如果加载器恰好在替换前写入了文件，新文件会放回原处，这次恢复停止并提示重试。真实游戏里没有触发过这个时机，只用测试模拟过。

2026-12-14 补记：v4.8.11（2026-12-10）已发布；v4.9.0 正在准备，包含 #183（预览图不再误用贴图、在线多张预览图和设为封面）、#184（已追踪 Mod 批量检查更新）、#185（角色文件夹语言判断和多层压缩包）和 #187（浮窗角色识别、更大的槽位图片、浮窗导览、功能搜索的核心/常用标签和收起按钮）。角色识别没有在真实游戏中核对；导览和标签只在深色主题和中文界面下截图检查过。

2026-12-10 补记：v4.8.10（2026-12-04）已发布；v4.8.11 正在准备，包含 #173（终末地只读的 Mod 兼容性检查）、#174（不再误报 3DMigoto Mod 的文件冲突）、#175 和 #177（下载时仓库页保持可用、下载未完成时拒绝改动它的角色和 Mod）、#176（设置文件被占用时重试保存）、#179（在线页的网络、图片和角色名单加载更流畅）和 #180（Mod 详情不再等翻译，翻译服务连不上时第一次失败就停止）。在线页的改动没有在慢速网络或翻译服务连不上的真实网络下手动核对；兼容性检查没有截图检查。

2026-12-04 补记：v4.8.9（2026-12-02）已发布；v4.8.10 当时正在准备，包含 #170（设置里的“网络”分组：系统代理、手动填写的 HTTP 或 SOCKS5 代理、不用代理，以及测试连接，对应 #169）、#168（发布流程直接生成 `SHA256SUMS.txt`）和 #171（界面测试分三部分并行）。代理的用户名和密码、按网站绕过代理没有做，等 #169 的回复；没有用真实的代理服务器手动试过；“网络”分组只在深色主题和中文界面下截图检查过。

2026-12-01 补记：v4.8.8（2026-11-30）已发布；v4.8.9 当时正在准备，包含 #166（在线页按“最近修改”排序、终末地补上小刻和米米诺、缓存的角色名单补上内置名单新加的角色、角色 A–Z 排序、去掉角色栏的“全部 Skins”）和绝区零角色分类的修复（GameBanana 新出现了角色分组）。A–Z 按钮和横向角色栏没有截图检查。

2026-11-30 补记：v4.8.7（2026-11-27）已发布；v4.8.8 当时正在准备，包含 #162（滚动区域的柔和边缘、页面和视图的切换动画、滚动条轨道、在线列表的对齐列）和 #163（exe 安装版、更小的 ZIP）。柔和边缘没有在浅色、高对比度和俄语下截图检查；安装界面只看过第一页。

2026-11-27 补记：v4.8.7 当时正在准备，包含 #160（功能搜索的 Windows 11 磁贴、从左下角弹出的按列动画、第一次之后直接使用、Tab 切换分组、指引框修复）和改回模糊亚克力背景。新磁贴没有在浅色、高对比度和俄语下截图检查。

2026-11-26 补记：v4.8.6（2026-11-26）已发布，手册和截图随后更新到 4.8.6。v4.8.5（2026-11-25）已发布；v4.8.6 当时正在准备，包含 #157（功能更好找：右键操作的按钮、能列出全部功能的磁贴搜索、上手清单、页面提示和帮助按钮）。新界面没有在高对比度主题和俄语下截图检查。

2026-11-25 补记：v4.8.4（2026-11-24）已发布；v4.8.5 正在准备，包含 #155（修复 #154：用目录联接部署的 Mod 无法关闭；仓库路径本身是链接时认不出自己的链接）和 #153（Windows App SDK 1.7.260224002）。联接部署的修复还没有在真实游戏和 EFMI 里核对。

| 优先级 | 项目 | 状态或缺口 |
| --- | --- | --- |
| 1 | A1 与 4.7、4.8.2、4.8.3 的实机核对 | 4.8.3：浮窗在真实游戏里发送 F10（保存预设、切换槽位）和角色跟随，托盘图标的右键菜单和双击，用真实启动器“运行启动器”，用真实账号点赞（见 [v4.8.3 验证记录](../verification/v4.8.3.md)）。4.8.2：新浮窗在真实游戏里的拖动、调整大小、贴边、按显示器记住位置、鼠标穿透、发送开关和键帽发送、F10 槽位切换、两种预设保存、浅色主题下的自动对比度；在线页点赞用真实账号登录（含两步验证和安全检查）、点赞和取消、重启后保持登录、清除登录（见 [v4.8.2 发布说明](../releases/v4.8.2.md)）。见[回归清单](./Regression-Checklist.md)的 4.7 部分：XXMI 启动三个游戏、全屏下的鼠标穿透、自动对比度、恢复“默认”槽位、批量操作、自动保存间隔、管理员权限下选文件、分享方案往返、联网请求；4.6.2 的 F10、按键发送、变体导入仍未勾选 |
| 2 | H 俄语收尾 | 请俄语使用者审校译文；俄语下检查 4.8.4 在线页的筛选行和分类栏；俄语下检查游戏内浮窗、下载/恢复/导入过程中的对话框、带真实数据的在线列表；英文系统和俄语系统的首次安装各试一次 |
| 3 | 窗口很小时的布局 | 已完成：约 670×530 时工作区、预设页和在线列表的工具栏都放得下，界面测试用中英俄三种语言检查每个页面 |
| 4 | 切换耗时 | 管理器自己的检查多在 0.1 秒内；慢的几秒主要是加载器每次刷新都重新编译自定义着色器（一套真实 Mod 的 112 个着色器在游戏外编译约 10.7 秒）。快捷键页可以打开加载器的着色器缓存；2026-12-24 在终末地真实使用中确认：打开后第一次加载编译约 4 秒，之后连续切换时，从换好文件到游戏读完新贴图约 1 秒，用户感觉几乎不用等。3 秒只读保持能否缩短仍取决于 A1 |
| 5 | B3 背景模式、B4 待生效队列 | 未做；B4 依赖 A1 的 F10 核对 |
| 6 | 预设与 Mod 原始默认值 | “默认”槽位已补建并跟随 Mod 更新；“清除加载器保存的值”未做 |
| 7 | F 其余 | F1 压缩、F4 Windows 版本实测未做 |
| 8 | J 界面结构拆分 | 已完成（4.8.0；收尾步骤 4–8 随 4.8.3）。主窗口约 3,600 行，剩下导航和页面之间的衔接；收藏和仓库的新建、编辑、删除对话框以后可以再拆。[界面结构拆分计划](./UI-Structure-Plan.md)和[界面外观优化方案](./UI-Fluent-Design-Plan.md)保留为历史；现在的结构见[软件结构](./Software-Structure.md) |
| 9 | C1 多选、C2 | Mod 列表多选未做；C2 的 WGC 2026-11-04 决定不做，只截取框选区域和组合包带图未做 |
| 10 | I 发布与分发 | 4.8.8 起每次发布附带按用户安装的 exe 安装器（Inno Setup），ZIP 不再带用户手册和截图。代码签名（SignPath 免费开源计划，或 Azure Artifact Signing，后者只面向美国和加拿大的个人）；GameBanana 申诉稿写于 4.7.1 之前，发送前要更新；4.7.1 之后的更新器还没单独查过 VirusTotal |
| 11 | 文档 | 手册、主页和 Wiki 已更新到 5.2.0（2026-12-31）。截图于同日用 5.2.0 重拍，包括“插件”“转换”页、“下载并转换为 EFF”和“存储空间”；中文文档使用中文界面的截图 |

---

## A. 4.6.2 收尾 / Closing out 4.6

### A1. 真实环境核对（只有实机能验证）

这些功能都只用合成数据、夹具或单元测试验证过。

| 核对项 | 来源 | 通过后 |
| --- | --- | --- |
| 真实游戏中浮窗保存：F10、等待写入、写入超时后选择读取现有文件 | #29、#56 | 更新验证记录 |
| 真实游戏中的按键发送和 F10 热应用 | #29 | 决定热应用是否继续标记“实验” |
| 用其他工具真实导出的变体文件导入 | v4.5 | 去掉“待验证”标记 |
| 新 Mod 的“默认”槽位与真实 Mod 声明 | #56 | 更新验证记录 |
| “更新”导航徽标、快捷键页的权限说明 | #49、#57 | 用夹具截图即可 |
| 英文界面和浅色主题下的仪表盘芯片跳转到工作区 | UI 重构 | 用夹具截图即可 |
| 真实预览版安装包走一遍更新设置写回 | v4.6.0 | 更新验证记录 |

实机清单已放进 [回归检查清单](./Regression-Checklist.md) 的“4.6.2 维护者清单”，由维护者试玩时逐项勾选。

### A2. 不稳定测试（S）

`ArchiveProcessRunnerTests.Run_TimeoutTerminatesHangingProcessAndItsChild` 在 CI 上偶发失败，#53 和 #56 都要重跑。之前已改过一次夹具（`bc44ca7`），问题仍在。失败日志（2026-10-27 至 10-29 的三次）都是 20 秒内没等到进程标记文件，也就是启动慢，不是子进程没有结束。做法：超时改为在夹具就绪后才开始计时，时长改为 1 秒；不靠加大超时掩盖。同一批日志里 `LoaderStateCaptureTests` 的一次失败发生在 2 秒上限下，现在的测试已是 10 秒并带重试，未再改动。

### A3. Discord 入口（S，已完成）

两个主页已有邀请链接（#59、#60）。设置页的 QQ 群旁边已加一行“Discord”（#61），Wiki 首页的“反馈与交流”已加同一链接（2026-11-02）。

### A4. 按键相关的界面问题（S）

来自 2026-11-02 的用户反馈：想改 Mod 按键，试了状态槽位和浮窗快捷键设置，都没有效果。以下问题是对照代码确认的；对方的 Mod 还没看到，也没有复现。

| 问题 | 现状 | 做法 |
| --- | --- | --- |
| 热应用提示说得太肯定 | 按键发送成功且文件未被改写，就显示“加载器已重新读取”（`MainWindow.HotReload.cs` 的 `HotReload.ReloadSent`）；游戏没有响应 F10 时，结果也一样 | 改成“已发送 F10，请到游戏里确认”，中英文都改。**已完成**（4.6.2，`8b1f447`；俄语随 4.7.3 加入时也是这个说法） |
| 界面没说明 Mod 按键不能在这里改 | 按键绑定只读、要改需编辑 INI，这些只写在文档里；状态槽位也没说明它不包含按键 | Shortcuts 页直接提示，并加“打开所在 INI”按钮；状态槽位说明它只保存参数值。**已完成**（4.6.2，`8b1f447`）；J5 起“显示 INI 文件”在按键绑定标题行的“…”菜单里 |
| 浮窗快捷键容易漏点“应用” | 下拉框选择后不生效，也没有未应用提示 | 选择后立即生效，或在未应用时给出提示。下拉框在 4.6.2 已改为立即生效；J5 去掉了剩下的“应用”按钮，改成“全局快捷键”开关 |

“在管理器内改 Mod 按键”不列入：等确认用户需求后再评估。它要写入 Mod 自身的 INI，必须备份和回滚，还要处理 Mod 更新后改动被覆盖的问题。

---

## B. 4.7 浮窗 / Overlay

### 现状

| 部分 | 现状 | 代码 |
| --- | --- | --- |
| 浮窗透明 | 只有背景随“不透明度”（10%–100%）变化，文字和按钮始终不透明；文字颜色可自定义，没有描边或阴影 | `ShortcutOverlayWindow.SetBackgroundOpacity`、`TransparentBackdrop` + 空模糊区域让 DWM 按像素混合 |
| 画面截取 | 角色跟随用 GDI `BitBlt` 截目标窗口客户区；要求游戏在前台、窗口完整在屏幕内；带 `CAPTUREBLT`，会截到覆盖在上面的浮窗 | `CharacterScreenCapture.Capture` |
| 预设数据 | 组合预设 `ConfigurationProfiles`、单 Mod 槽位 `ModPersistentSlots` 都在 `beta-shell.json`，没有图片字段 | `Models/ModPersistentSlot.cs` 等 |

### B1. 透明模式：元素底板和文字阴影（S，已实现）

已实现并用测试图案截图核对过 20% 和 100% 背景；真实游戏画面和屏幕阅读器仍待核对。按钮文字本身没有阴影，靠底板保证可读。

**问题**：不透明度调低后，浅色或花哨的游戏画面上文字难以辨认；整块背景要么挡画面，要么太透。

1. **元素底板**：每个按钮、标签和槽位卡片保留一层独立的半透明圆角底板，透明度和整体背景分开设置（新增“元素底板不透明度”）。整体可以很透，文字下面仍有底色。
2. **文字阴影**：WinUI 的 `TextBlock` 没有描边属性。可以用 Composition `DropShadow` 给文字加 1–2 像素的深色阴影（`TextBlock.GetAlphaMask()`），只在不透明度低于 60% 时启用，避免影响性能。

### B2. 预设截图预览，第一阶段（M，已实现）

**已实现**：`PresetPreviewStore` 及其测试；可选字段 `PreviewFile`；默认关闭的“在浮窗保存预设时截图”和隐私提示；浮窗保存时在 F10 之前截图，近乎纯黑的画面不保存；浮窗状态槽位的缩略图、悬停放大和只显示文字的开关；主窗口状态槽位下拉框和组合预设列表的缩略图；选中预设后可从游戏截取、选择本地图片或清除；恢复确认框里的“保存时”图片；删除预设时删图，启动时清理孤立文件。

**与下面设计的差异**：只在截图的一瞬间设置 `WDA_EXCLUDEFROMCAPTURE`，然后恢复；一直设置会让浮窗从录屏和直播画面里消失。主窗口保存预设时不自动截图，要在保存后用“设置预览图”。

**框选角色（2026-11-02 新增）**：浮窗开启槽位切换后，“框选角色”把浮窗动画变成带边框的透明取景框，用户框住角色并截取，图片归当前槽位；之后点图片就切换到该槽位。框选结果只取落在游戏窗口内的部分。

**图片切换（2026-11-02 新增）**：浮窗的“图片切换”以动画移到屏幕中央，横向列出当前 Mod 各状态槽位的图片，选择后切换到对应槽位并恢复浮窗。组合预设要关游戏才能恢复，所以不在列表里。

**锁定大小和默认区域（2026-11-02 新增）**：取景框可以锁定大小，并设为默认区域（按游戏窗口的比例保存）。设好后，保存单 Mod 预设时自动截取这个区域；组合预设仍截整个窗口。

**切换耗时**：F10 发送后文件固定保持 3 秒只读（`LoaderHotReload.DefaultHold`），期间不能再次切换。这段时间不会推迟游戏生效，但原来界面要等它结束才更新；现在按键发出就更新。图片切换也不再等退出动画才开始切换。游戏重载 Mod 的时间不受管理器控制。

**已验证**：维护者实测自动截图和框选可用（2026-11-02）。

**未验证**：窗口化、无边框、独占全屏三种模式逐一核对。

**目标**：保存组合预设或单 Mod 槽位时附带一张游戏画面缩略图；浮窗和主窗口的预设列表用缩略图辨认；恢复前可以对照“保存时的样子”。

**截取**

1. **时机**：浮窗保存流程在发送 F10 **之前**截取。F10 会让画面短暂重载，之前的画面就是要保存的状态；截图失败不影响保存，只是没有预览。
2. **排除浮窗自身**：对浮窗窗口调用 `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)`（Windows 10 2004 起），截图里就不会出现浮窗，也不用临时隐藏它。旧系统退回到截图前短暂隐藏浮窗。
3. **方式**：沿用 `BitBlt`，适用于窗口化和无边框全屏。检测到整张近乎纯黑时提示“此画面无法截取”。
4. **主窗口**：状态槽位和组合预设增加“设置预览图”：从游戏截取（需要选中游戏窗口）或选择本地图片；可以清除。

**存储与数据**

- 文件放在 `WinUI3/snapshots/preset-previews/<仓库 ID>/<预设 ID>.jpg`：长边缩到 1280 像素，JPEG 质量 90，约 80–250 KB（原为 640 像素、质量 80；浮窗预览图模式在高 DPI 屏上需要更大的图才清晰，旧图不会自动重截）。
- 预设对象增加可选字段 `PreviewFile`（相对路径），旧配置没有这个字段也能用。
- Core 新增 `PresetPreviewStore`：路径规则、写入（临时文件替换）、删除预设时一起删、启动时清理孤立文件。都可以单元测试；缩放和编码在界面层用 `BitmapEncoder`。
- 安装包和升级不覆盖 `snapshots/`（现有规则已排除）。

**隐私**

- 截图可能包含 UID、昵称和聊天内容。“保存预设时截图”默认**关闭**，首次开启时说明这一点。
- 诊断报告和问题反馈不包含预览图。

**界面**

- 浮窗：槽位从文字按钮改为“缩略图 + 名称”的卡片，可以切换回紧凑的文字列表；鼠标悬停放大。
- 主窗口：状态槽位的下拉框改为带缩略图的列表；组合预设卡片显示预览图；恢复确认对话框显示“保存时”的图片。

**验证**

- Core：路径、写入、清理的单元测试。
- 夹具：用测试窗口验证截图内容正确，并且排除了浮窗自身。
- 实机：窗口化、无边框和独占全屏三种模式各截一次，确认黑屏检测。

### B3. 透明模式：其余项（M）

自动对比度已实现（#69）：默认关闭，背景低于 60% 时每 1.5 秒看一眼浮窗后面的画面，切换深色或浅色文字，条件结束即恢复用户颜色；需要 Windows 10 2004 以上。

鼠标穿透、HUD 紧凑布局和外观预设（清晰、平衡、极简）已实现。穿透不保存到配置，用显示/隐藏浮窗的快捷键恢复，没开快捷键时不允许开启。紧凑布局暂不支持调整字号。真实游戏里未验证。

按收益排序：

1. **背景模式（M）**：把“透明 / 模糊 / 实色”做成三选一。模糊用 DWM 模糊或 `DesktopAcrylicController`；独占全屏下模糊无效，退回为透明；需要实测对游戏帧率的影响。
2. **鼠标穿透（S）**：可选“只显示，不响应点击”（`WS_EX_TRANSPARENT`），用全局快捷键切换回可点击。适合把按键提示常驻在画面角落。
3. **HUD 紧凑布局（S）**：只显示当前 Mod、槽位缩略图和按键，隐藏设置行；字号可以调整。
4. **外观预设（S）**：清晰、平衡、极简三档，一键套用上述组合。
5. **自动对比度（M，可选）**：每 1–2 秒截取浮窗下方的一小块画面（复用截图代码，排除浮窗自身），按平均亮度切换浅色或深色文字和底板。默认关闭，只在透明度低时运行。

**B1、B3 的验证**：在亮、暗、高饱和度三类场景截图对比；屏幕阅读器名称；100%、150%、200% 缩放；鼠标穿透开关后焦点不被抢走。

### B4. 待生效队列（M）

**问题**：运行中连续切换多个 Mod 的槽位时，每次都重载会造成多次卡顿。开始前先核实浮窗现在的连续切换是否已经合并重载。

1. 增加“切换槽位后立即重载”开关。关闭时，选择只进入队列，同一个 Mod 只保留最后一次选择。
2. 浮窗和主窗口标出待生效的槽位；重载按钮显示数量，例如“立即生效 (3)”。
3. 确认后一次写入所有值，只发送一次 F10，继续走 `LoaderHotReload`；发送失败或文件未保留时，队列不清空，并提示原因。
4. 用户可以清空队列。退出软件或切换仓库时不静默丢弃：有待生效项就提示。

**验证**：Core 测试去重、部分失败和清空；实机确认一次 F10 后所有 Mod 都生效。依赖 A1 的 F10 核对。

---

## C. 4.8 功能 / Features

### C1. 仓库批量操作（M，大部分已实现）

已实现（#68）：Mod 列表旁的“批量”对话框，可加入组合预设、复制到文件夹、删除；批量加标签原来就有。删除和单个删除一样是永久删除，不进回收站；无法确认加载器链接的 Mod 不删除（#79）。批量导出成组合包已补上（#69），只含 Mod 文件。

设计稿里还没做的部分：Mod 列表多选后批量加标签、加入组合预设、导出、删除。删除走现有的确认和回收流程。设计稿中 Ctrl+K 的部署和在线搜索动作之前决定不做，仍然不列入。

### C2. 预设截图预览，第二阶段（M）

2026-11-03：维护者认为现有 `BitBlt` 截图暂时够用，WGC 往后放。2026-11-04：维护者决定不做 WGC，优先做 J 界面结构拆分。

- **Windows.Graphics.Capture（WGC）**：独占全屏、HDR 和部分 DirectX 游戏下 `BitBlt` 会得到黑屏或错误颜色。
- **只截取框选区域**：复用角色跟随的框选界面，只保存角色所在的区域，也能避开 UID。
- **组合包包含预览图**：可选。现有版本会拒绝 `Version` 不是 1 的清单和未知字段，所以新增内容的组合包无法被旧版导入，不能“旧版忽略图片”。做法见 F3。

### C3. 终末地修复器集成（已搁置）

2026-11-02 决定先搁置，见“搁置”一节。

2026-12-04：先做了不依赖修复器的一步——终末地仓库的只读兼容检查（`EndfieldModCompatibility`，仓库页“检查终末地 Mod 兼容性”）。它读出 Mod 要求的 EFMI 版本、dHash 对 XXMI DLL 的要求、缺 `match_index_count` 的旧写法、RabbitFX 依赖和 Intel 合并骨架，不写任何文件。调用修复器本身（#8）仍搁置。

### C4. 瞬态变量过滤（S–M，已实现）

已实现（#68）：`TransientVariablePolicy`，规则取自维护者仓库里 1443 个真实变量名，只过滤菜单开关、页码和菜单位置。主窗口保存或更新槽位时列出被略过的变量，可逐项保留；浮窗保存直接略过并报数量；设置里可以整体关闭。只作用于保存，已保存的槽位不变。

**问题**：菜单开关、页码、拖拽坐标这类变量会随操作变化。它们参与比较时，预设容易被误判为“已改动”；参与恢复时，会把 UI 状态一起写回。

- Core 新增可单元测试的过滤规则，用在槽位的保存、比较和恢复中。
- 规则宁可少过滤：名称含 `slider`、`page` 的变量可能正是外观参数。保存时列出被过滤的变量，用户可以逐项保留，也可以整体关闭过滤。
- 已保存槽位里的值不删除，升级后不改变恢复结果，除非用户重新保存。
- 用真实 Mod 的变量名建测试样本，同时覆盖应过滤和不应过滤的例子。

### C5. 轻量方案分享（M，已实现）

已实现（#69）：`PresetShareService` 和组合预设页的“分享方案”“导入方案”。导入前显示匹配率、缺失的 Mod 和游戏不一致警告，只导入已有的 Mod，并为每个 Mod 新建同名状态槽位（同名不覆盖）。

**目标**：只分享组合预设的选择和参数值，不带 Mod 文件；对方自己已有这些 Mod 时可以直接套用。它与组合包并存，也避开了 Mod 文件的再分发问题。

- 使用独立的文件格式和版本号，不改组合包的校验规则（见 F3）。
- 导入前先预览：匹配率、缺失的 Mod，以及仓库不是同一游戏时的警告。
- 导入时可以重命名。需要的状态槽位不存在就新建，同名时不覆盖。
- 按不可信输入校验：路径、键名和数值都要检查，与组合包的安全要求一致。

### C6. 自动保存间隔设置（S，已实现，未实机确认）

已实现（#68）：快捷键页可把 d3dx.ini `[System]` 的 `settings_auto_save_interval` 改为 5、10、30、60 秒，修改前备份并记下原值，可恢复。找不到该键时不修改。较短间隔是否造成卡顿尚未实测。

在设置中调整 `d3dx.ini` 的 `settings_auto_save_interval`，缩短后状态能更快写入 `d3dx_user.ini`，减少“文件还没写入”的情况。

- 提供几个固定选项，并可恢复原值；写入前备份，缺少该键时明确提示，不猜测文件位置。
- 说明修改后需要重载才生效，并实机确认；同时测量较短间隔是否造成卡顿。

---

## D. 工程清理 / Cleanup

穿插在功能分支之间做，不单独发版。数字是 2026-10-31 在 `src/` 统计的。

| 项 | 现状 | 做法 | 工作量 |
| --- | --- | --- | --- |
| `BetaLocalization.EnToZh` | 已完成：合并进 `zh-CN.json`（47 处中文按原运行效果保留）后删除 | — | — |
| 界面自动化测试 | 已建立：`tests/UI.Tests`（FlaUI）和 `scripts/test-ui.ps1`，19 个冒烟测试，覆盖首次安装、各页面、仓库视图、设置两种布局、在线页布局切换、更新页检查间隔，以及切换空源目录仓库的崩溃回归；不在 CI 中运行 | 重构前补对应页面的测试 | — |
| 快捷键页 ViewModel | 只有布局策略，是 UI 重构唯一没有 ViewModel 的主要页面 | 按其他页面的方式抽出并补测试；最好在 B 之前或同时做 | M |
| `async void` 处理器 | 已审查 68 个：只有在线详情的上一个/下一个没有保护，已套上 `RunUiActionAsync` | — | — |
| 运行时 `L(中, 英)` | 已完成：文字常量迁到语言文件；其余 `L()` 传的是运行时状态（下载、在线状态），保留。另删除了 `MainWindow.Updates.cs` 里 68 行 `#if false` 死代码 | — | — |
| 空 `catch` | 已完成：17 处补上为什么可以忽略的说明 | — | — |
| `MainWindow.RefinedWorkspace.cs` | 已完成：设置页、主页路径区、仓库页外框，以及角色卡片、Mod 卡片、工具栏和详情页脚都在 XAML 中声明；代码只添加动态内容（视图按钮、状态筛选、封面视图、标签工具）并按断点调整 | — | — |
| 大文件 | `RepositoryWorkspace`（1514 行）、`OnlineCharacters`（1407 行）等 | 只在相关功能改动时拆分 | — |
| 在线数据层 | 已完成：请求和解析都在 Core，有模拟 HTTP 测试——GameBanana 分类列表（`GameBananaCategoryClient`）、角色目录（`CharacterCatalogClient`：米游社 Wiki、终末地官网干员、GameBanana 角色分类、HoYoWiki 英文名）、软件更新（`ApplicationUpdateClient`：最新版本、下载、SHA256 校验）、翻译（`TextTranslationClient`）、图片下载重试（`OnlineImageDownloader`）、下载数（`GameBananaDownloadCounts.FetchAsync`）。窗口层只留缓存和界面状态，不再直接发请求 | — | — |
| 已合并的远程分支、旧工作树 | 13 个远程分支；`foundation`、`layout`、`online`、`tests` 等工作树的分支都已合并 | 维护者确认后清理 | S |

不再列入：`SectionCard` 控件（UI 重构已完成，没有页面需要它）。

---

## E. Linux 尝试 / Linux experiment（已搁置）

2026-11-02 决定先搁置。以下方案保留，恢复时开始前要按当时的代码重新核对。

### 已确认的范围（2026-10-29）

Linux 只是一次**跨平台开发尝试**，在 **Ubuntu 虚拟机**里开发和测试，只做基础功能，不连接游戏。

| 做 | 不做 |
| --- | --- |
| 仓库设置与扫描（角色、Mod、标签） | 按键发送、F10 热应用、全局快捷键 |
| Mod 部署与移除（符号链接；复制模式） | 置顶浮窗、截图、角色跟随 |
| 压缩包导入（系统的 `7z` / `bsdtar`） | 内置终末地启动 |
| 组合预设、状态槽位的文件读写（对测试用的 `d3dx_user.ini`） | 软件自更新、安装包更新器 |
| 可选：在线浏览与下载（Core 已有，网络可用即可） | 发布到正式渠道；Windows 版不受影响 |

### 步骤

0. **虚拟机环境（约半天）**：Ubuntu 24.04 LTS。
   - `sudo apt install dotnet-sdk-8.0 p7zip-full libarchive-tools git`，然后克隆仓库。
   - `dotnet build src/IntegratedModManager.Core` 和 `dotnet test tests/Core.Tests` 应能直接构建：测试项目是 `net8.0`，只链接了几份不依赖 WinUI 的适配器源码。
   - 14 个测试文件涉及目录联接、`tar.exe`、`7z.exe` 或 Bandizip，在 Linux 上可能失败，这是第 1 步要处理的清单。
1. **平台抽象（S–M）**：
   - 部署链接：抽出接口，Windows 用目录联接，Linux 用符号链接（`Directory.CreateSymbolicLink`）；“读取链接目标”“判断是否指向仓库”同样按平台实现。
   - 压缩工具查找：Linux 找 `7z`/`7zz`/`bsdtar`，不提供 Bandizip。
   - 数据目录：Linux 放在 `~/.local/share/IntegratedModManager`（XDG）。
   - 测试：只适用于 Windows 的用例改为按系统跳过，或者改写成两个平台都能跑；新增符号链接部署的测试。
2. **Linux CI（S）**：在 GitHub Actions 加一个 `ubuntu-latest` 任务，只跑 Core 和 Data 测试。现有 Windows 任务和发布流程不变。
3. **界面原型（M）**：新建一个独立的 Avalonia 项目（例如 `src/Linux.Avalonia`），不改 WinUI 项目。
   - 只做三页：仓库设置、角色和 Mod 列表、部署与移除，再加一个状态槽位读写页。
   - 现有 ViewModel 依赖 WinUI 类型（例如图片源），不能直接复用；新建小而独立的 ViewModel，逻辑都调用 Core。
   - 选 Avalonia 而不是 Uno：要的功能少，Avalonia 在 Linux 上更成熟，也不用处理 WinUI 代码里的 Win32 调用。
4. **打包（S）**：`dotnet publish -r linux-x64 --self-contained -p:PublishSingleFile=true`，打成 tar.gz，只在虚拟机里手动测试，不进 GitHub Release。

### 如果以后要连接游戏（背景，不在当前范围）

游戏在 Linux 上通常通过 Wine 或 Proton 运行，Mods 目录和 `d3dx_user.ini` 在 Wine 前缀里。能否运行取决于各游戏的反作弊，本项目无法保证。

| 功能 | Linux 上 | 说明 |
| --- | --- | --- |
| 按键发送与 F10 | 受限 | X11 或 XWayland 可用 XTest；纯 Wayland 需要 `uinput`（要权限）或桌面门户 |
| 全局快捷键 | 受限 | X11 可用；Wayland 需要 GlobalShortcuts 门户，各桌面支持不一 |
| 置顶浮窗 | 受限 | X11 可以置顶；Wayland 没有通用做法，KDE 和 wlroots 系可以用 layer-shell |
| 截图与角色跟随 | 受限 | 通过 PipeWire 屏幕共享门户，需要用户授权 |
| 内置终末地启动 | 不适用 | 依赖 Windows 签名进程链 |
| 软件自更新 | 需重写 | 改用 AppImage 或 Flatpak 的更新方式 |

用 Wine 运行 Windows 版不可行：WinUI 3 / Windows App SDK 在 Wine 下基本无法运行。

---

## F. 测试整合与兼容 / Test consolidation and compatibility

### 现状（v4.6.1 的测试结果，2026-11-01 统计）

| 项目 | 测试方法 | 运行用例 | 行 / 分支覆盖率 | 门槛 |
| --- | --- | --- | --- | --- |
| Core | 698 | 1375 | 94.1% / 88.0% | 90% / 85% |
| Data | 19 | 24 | 88.6% / 89.1% | 70% / 60% |
| 更新器 | 23 | 32 | 61.9% / 63.7% | 60% / 55% |
| 终末地启动 | 36 | 47 | 81.7% / 76.5% | 75% / 65% |

结论：

- **不是慢，也没有明显的重复。** 全部用例累计 67 秒，其中 40 秒是 `ArchiveProcessRunnerTests` 的两个 20 秒超时测试，其中一个也是 CI 上不稳定的那个。没有函数体完全相同的测试，只有 11 个方法仅字面量不同。
- **CI 的主要时间不在测试。** 一次约 5.5 分钟：代码风格检查 2 分 45 秒，测试和构建 1 分 50 秒。
- **所以压缩主要换来可读性，不是速度。** 预计能减少约 10% 的测试代码，这是粗估，以实际整合结果为准。
- **真正的缺口在兼容。** 见 F2、F3。

### F1. 整合压缩（M）

按风险从低到高分批做，每批一个 PR：

1. **两个 20 秒测试（S，与 A2 合并）**：先查清失败原因。夹具把启动 PowerShell 和等待超时混在一起，考虑改成等子进程启动后再计时，或者用短超时的小辅助程序。目标是这个类从 40 秒降到几秒，并且不再偶发失败。
2. **合并为 `[Theory]`（S–M）**：11 个只差字面量的方法，以及约 60 个前缀相同的短测试（`PathSafety`、`ParseSha256`、`Rar5.Validate` 等）中确实结构相同的部分。用例数不减少，只减少代码。
3. **共用夹具（S–M）**：临时目录、Mod 目录和 `d3dx_user.ini` 的搭建代码抽成共用助手，先从最大的 `CombinationBundleTests`（674 行）、`XxmiIntegrationTests`（459 行）、`LocalUpdateAgentTests`（439 行）开始。
4. **压缩参数矩阵（S）**：`CombinationBundleTests` 84 个用例、`RepositoryWorkspacePolicyTests` 71 个、`ShortcutKeyPlanTests` 59 个、`Rar5ArchiveValidatorTests` 57 个。同一分支的多组等价数据只留代表值。
5. **删除（S，最后做）**：逐个测试收集覆盖率，列出“没有独占覆盖”的候选，再人工审核。覆盖率只是线索：没有独占覆盖也可能在检查不同的结果。

**删除规则**

- 可以删：只验证框架行为或常量；等价的重复数据；已被上层测试完全包含，并且失败时不会提供额外信息的测试。
- 不删：路径逃逸和压缩包安全、回滚和崩溃恢复、配置读写、更新器、已修复问题的回归测试，以及这次新增的兼容测试。
- 四组覆盖率门槛不降低。更新器只比门槛高约 2 个百分点，这部分只合并不删。
- 每个 PR 说明删了什么、为什么，并列出前后的用例数和覆盖率。

此前整理目录时定的是“只整理不删减”；这一节是新的决定，范围以上述规则为准。

### F2. 跨平台兼容（S–M，也是 E 的第 1 步）

E 搁置期间，只做下面“顺序和完成标准”里列出的跳过机制和键名测试，其余随 E 恢复。

| 问题 | 规模 | 处理 |
| --- | --- | --- |
| 非 Windows 时测试直接 `return`，结果显示为通过 | 18 个测试 | 改成统一的 `WindowsFact` / `WindowsTheory`，显示为跳过 |
| 路径字面量写死反斜杠或盘符 | 59 个、19 个测试 | 属于路径行为的改成 `Path.Combine`；专门测 Windows 路径规则的标记为只在 Windows 运行 |
| 目录联接、PowerShell、`tar.exe` 等 | 23 个、13 个测试 | 抽象部署链接和工具查找后，分成共用契约测试和平台实现测试 |
| `DirectoryLinkDeployment` 的 P/Invoke、`Environment.SystemDirectory` 里的 `tar.exe` | Core 里 2 类 | 按 E 第 1 步抽象 |
| 路径比较大多不区分大小写 | Core 46 个文件用到 `OrdinalIgnoreCase` | Linux 文件系统区分大小写。逐类确认，并为“只差大小写的两个目录”加测试 |

**必须保留的约定**：3DMigoto 的键名固定用反斜杠。现在已经把 `GetRelativePath` 的结果转成 `\`，要加一个 Linux 上也运行的测试锁定键名，避免符号链接或路径抽象改动后，已保存的槽位失效。

### F3. 版本和数据兼容（M）

| 问题 | 风险 | 处理 |
| --- | --- | --- |
| `beta-shell.json` 没有任何测试；模型在 WinUI 项目里，但不依赖 WinUI 类型 | 重命名或改类型时，旧配置静默丢设置 | 已完成：模型链接进 Core 测试；`tests/Core.Tests/Configuration/Samples` 有 4.5.2、4.6.1 的样本，测试读入和写回 |
| 配置没有 `ExtensionData` | 新版配置经旧版保存后，新字段丢失；回退版本时会发生 | 已完成：顶层、在线偏好、仓库、组合预设和状态槽位保留未知字段。从这一版起才生效，更早的版本仍会丢字段 |
| 组合包只接受 `Version` 1，并拒绝未知字段 | C2 加预览图后，旧版无法导入 | 预览图放进单独的可选条目；先确认旧版校验是否接受额外文件，不接受就升到版本 2，并在界面说明需要新版 |
| 升级测试只从上一版开始 | 跨多个版本升级没有验证 | 发布前额外从最早支持的版本升级一次 |
| 旧格式代码没有退役规则：`config.ini`、4.1.1–4.2.0 的 EndfieldBridge 迁移 | 只增不减 | 定支持范围。建议：配置一直可读；4.x 期间保留迁移，5.0 再评估 |

### F4. Windows 版本（S）

- 主页写的是 Windows 10 1809 以上，`TargetPlatformMinVersion` 也是 17763，但 CI 只有 `windows-latest`，验证记录和测试文档里也没有 Windows 10 的记录。
- 建议在虚拟机上用 Windows 10 22H2 和 1809 各做一次启动和部署冒烟测试。过不了就把主页的最低版本改成实测结果。
- 新功能使用新系统 API 时要有退路，例如 B2 的 `WDA_EXCLUDEFROMCAPTURE` 需要 2004 以上。

### 顺序和完成标准

1. F1 第 1 项（并入 A2）。
2. F3 的配置样本和未知字段：在 B2 给预设加 `PreviewFile` 之前完成。
3. F2：跳过机制和键名测试先做，其余随 E 一起搁置。
4. F1 第 2–5 项，穿插进行。
5. F4，在下一个正式版之前。

完成标准：CI 不再偶发失败；Core 测试累计时间明显低于现在的 65 秒；覆盖率门槛不变；旧配置样本全部能读入并写回；只适用于 Windows 的测试不再“假通过”。

---

## G. 适配其他游戏 / Other games

**目的**：软件要在其他游戏的发布页上架，第一次打开不能默认是中文和终末地，其他游戏也要能一键启动。2026-11-02 提出，尚未实现。

**现状**

| 部分 | 现状 | 代码 |
| --- | --- | --- |
| 界面语言 | 固定默认中文，不读取系统语言；只能在设置页手动切换 | `MainWindow.xaml.cs` 的 `_currentLanguage`，`LoadConfig` |
| 默认仓库 | 没有配置时自动建一个“默认仓库”，在线来源和 Wiki 都指向终末地 | `LoadShellConfig` |
| 其他默认值 | 新建仓库、编辑对话框和在线页都回退到 `DefaultOnlineGameName` | `MainWindow.Repositories.cs`、`MainWindow.Dialogs.cs`、`MainWindow.OnlineFeed.cs` |

### G1. 按系统语言选择界面语言（S，已实现）

系统界面语言有对应的语言文件时就用它（4.7.3 起有中文、英文、俄语；繁体中文用中文），否则用英文。规则在 Core 的 `UiLanguagePolicy`，有测试。结果写入 `config.ini`，之后不再跟随系统变化。中文系统的首次启动已实测；英文系统未实测，该分支只有单元测试。

### G2. 选择默认仓库预设（S–M，已实现）

已按下面的做法实现。空的游戏和分类现在表示“没有游戏”；旧配置的空字段在第一次读入时写成原来的终末地值（`RepositoryGameMigration`，只运行一次），所以已有仓库不变。

1. 主窗口显示后弹窗，列出 `BuiltInRepositoryPresets` 中的预设，并提供“自定义 / 稍后设置”。弹窗文字使用 G1 选出的语言。
2. 选择预设后按所选游戏建立仓库；选择“稍后设置”或关闭弹窗时，建立不绑定任何游戏的空仓库，下次不再弹出。
3. 去掉回退到终末地的默认值：逐处核对 `DefaultOnlineGameName`、`DefaultOnlineCategoryId` 和 `EndfieldOfficialWikiUrl`。已有仓库的配置不能因此改变，字段为空的旧仓库如何处理要先确认。

### G3. 其他游戏的一键启动（M，部分实现）

**已实现**：原神、崩坏：星穹铁道、绝区零的仓库，启动器是 XXMI（或未填写但能找到默认路径）时，“运行启动器”调用 `--nogui --xxmi <导入器>`。启动前检查 XXMI 配置里有没有导入器和游戏目录。导入器名称已对照本机 XXMI 配置确认。启动器是其他程序时行为不变。

**已补充**：仓库编辑对话框可手动选择导入器（#68）。

**未验证**：三个游戏的实机启动和 Mod 加载；账号风险提示是否也要显示；`--nogui --xxmi` 对这三个导入器的实际效果。

**原有方案**：XXMI 集成只支持终末地。启动时固定调用 `--nogui --xxmi EFMI`（`EndfieldLauncher.cs`），配置读写也只认 `Importers.EFMI`（`XxmiIntegration.cs`），入口只对终末地仓库显示（`CanUseEndfieldBridge`）。其他游戏的仓库只能直接运行填写的启动器程序，不会指定游戏。

**做法**

1. 内置预设增加对应的 XXMI 导入器：原神 `GIMI`、崩坏：星穹铁道 `SRMI`、绝区零 `ZZMI`。名称和命令行参数要先对照当前版本的 XXMI 确认。
2. 其他游戏直接调用 `XXMI Launcher.exe --nogui --xxmi <导入器>`，由 XXMI 自己启动游戏，不改写 XXMI 配置。终末地的适配、回调和恢复点是它特有的启动方式需要的，不推广到其他游戏。
3. 复用现有的 XXMI 路径查找。XXMI 没有这个导入器或未配置游戏目录时，提示用户到 XXMI 里设置，不静默失败。
4. 自定义仓库可以手动选择导入器，或继续直接运行自己填写的程序。没有选择时行为不变。

**验证**：Core 测试预设到导入器的对应关系和命令行参数；三个游戏的实机启动需要维护者或用户配合，要确认 Mod 确实加载，并核对账号风险提示是否也要显示。

### 只在第一次安装时生效

G1 和 G2 用同一个判断：`config.ini` 和 `beta-shell.json` 都不存在。升级不会触发，因为这两个文件会保留。两个文件分开加载，判断要在加载之前算好，不能在其中一个已写入后再算。

**验证**：Core 测试语言规则和首次安装判断；用空目录分别以中文和英文系统语言启动；从 4.6.1 升级，确认语言、仓库都不变且不弹窗；关闭弹窗后重启，确认不再弹出。

---

## 搁置 / On hold

- **#15 在线详情页原生闪退（`0xc000027b`）**：未再复现，没有转储，根因未确认。等到能捕获 stowed exception 转储再处理；不把其他崩溃的修复算作解决了它。
- **C3 终末地修复器集成（#8，M–L）**：2026-11-02 决定先搁置。如果恢复：先做可选安装、打开原工具和只读扫描报告；管理器内确认修复以后再评估；下载完成后不自动修复。细节和已有静态核查见 [#8](https://github.com/uyujkk/Integrated_Mod_Manager/issues/8)。开始前要重新核查上游当前版本。
- **#9 角色定向修复**：依赖 #8 的集成和结果协议，随 C3 一起搁置。
- **E Linux 尝试**：2026-11-02 决定先搁置，方案保留在 E 节。F2 中依赖它的部分一起搁置。
- **`[Present]` 一次性注入（备用方案）**：在 Mods 下放一个隐藏的桥接 ini，重载后第一帧注入目标值，等重载结束再写回 `d3dx_user.ini`。代价是多一个文件，还要配置等待时间。只有 A1 证明只读方案不可靠时才评估，现在不做。

## 已完成，不再跟踪 / Done

这些出现在旧计划（`FollowUp-Plan.md`、[FollowUp-2026-10-24](./FollowUp-2026-10-24.md)）里，现在都已合并：角色头像、单选或多选链接规则、状态槽位和变体、写入 Mod 默认值、整份快照、F10 热应用、浮窗保存前 F10、浮窗刷新、多参数响应速度、中性名称和功能标记、`src/` `tests/` 结构、UI 重构第 0–6 阶段、默认槽位（#56）、排版修复（#57）。4.6.2 收尾的 A2 不稳定测试、A3 Discord 入口、A4 按键提示已在 #61 完成。4.7.1–4.7.3 和 #93 的内容见上面的“未完成内容”开头。

## 仍然有效的决定 / Standing decisions

- 部署路径保持 `Mods/<Mod 名>`，已有参数键名和槽位不受影响。
- 自己实现，不移植 GPL 代码；许可证不变。界面和文档不出现其他管理器的名称，变体文件名只保留在导入筛选条件里。
- 写入 Mod 自身 ini 必须备份，并且能回滚。
- F10 热应用和自动翻译保持“实验”标记，直到通过实机核对。

## English summary

- **A. 4.6.2 close-out (S):** real-game checks (overlay save and F10, key sending, real variant files, Default slots), plus the fixture-checkable Updates badge and privilege note; find the cause of the flaky archive timeout test; add the Discord link to Settings and the wiki home page; from user feedback, stop the hot apply message claiming the loader reloaded when only F10 was sent, say in the UI that Mod keys are read-only (with a button to open the INI) and that slots hold no key bindings, and make the overlay hotkey picker hard to leave unapplied.
- **B. 4.7 overlay (M–L):** per-element backing and text shadows first; then preset screenshots phase 1 (capture before F10, exclude the overlay, 640 px JPEGs under `snapshots/preset-previews/`, off by default because screenshots can show UIDs); then background modes, click-through, a compact HUD and appearance presets; then a pending queue that applies several slot choices with one F10.
- **C. 4.8 features (L):** batch actions in the Mod list; screenshots phase 2 (Windows.Graphics.Capture, region-only capture, previews in bundles); a reviewable filter for transient variables such as menus and page numbers; lightweight sharing of presets without Mod files, with a match preview on import; a setting for the loader's auto-save interval.
- **D. Cleanup (woven in):** fold `BetaLocalization` into `zh-CN.json`, add a shortcuts page ViewModel, guard the 67 `async void` handlers, finish string and empty `catch` leftovers, move online fetching to Core, remove merged branches after confirmation.
- **E. Linux experiment (1–2 weeks, on hold since 2026-11-02; the parts of F2 that depend on it wait too):** Ubuntu VM, basic features only, no game connection. VM setup, platform abstraction (symlinks, archive-tool lookup, XDG, OS-specific tests), an `ubuntu-latest` CI job, a small separate Avalonia prototype, and an unreleased `linux-x64` tar.gz. The Windows build is unaffected.
- **F. Tests and compatibility (M–L):** the suite is neither slow nor visibly duplicated: 67 s in total, 40 s of it in two timeout tests, one of them the flaky one. Consolidate in low-risk batches (fix those two, merge into `[Theory]`, shared fixtures, smaller data matrices), then delete only reviewed candidates, keeping safety, rollback, config and updater tests and all coverage gates. The real gaps are compatibility: `beta-shell.json` has no tests and drops unknown fields, bundles reject other versions and unknown fields, 18 tests pass silently off Windows, and Windows 10 is claimed but has no recorded test.
- **G. Other games (M, before publishing for other games):** on a first install only, pick the UI language from the system language (Chinese or English), and ask for the default repository preset instead of assuming Endfield; upgrades are unaffected. One-click launch for Genshin Impact, Honkai: Star Rail and Zenless Zone Zero through XXMI's own importers, without rewriting XXMI's configuration. Needs real-game checks.
- **On hold:** #15 (needs a crash dump), C3 the optional Endfield repair tool (#8, set aside 2026-11-02), #9 (needs #8), E the Linux experiment, and one-shot `[Present]` injection, a fallback to evaluate only if A1 shows the read-only method is unreliable.
- **H. Languages (S):** shipped in 4.7.3: UI languages as files (#86) and a Russian interface with layout fixes (#91). Left: a native-speaker review, and checking the overlay, in-action dialogs and live online lists in Russian.
- **J. UI structure — done, shipped in 4.8.0** (see [Software Structure](./Software-Structure.md)). The original plan, **(L, about 5–7 weeks in 9 PRs):** split the 67-file `MainWindow` into six pages plus a service layer, staying on WinUI 3 with the same look (Settings moves to `SettingsCard`); see the [UI structure plan](./UI-Structure-Plan.md). Per-page Fluent appearance work is planned separately in the [UI Fluent design plan](./UI-Fluent-Design-Plan.md) (new stages J1T and J1N plus `-b` PRs, always committed apart from the structural moves). Screenshot phase 2 (WGC) was dropped on 2026-11-04.
- **I. Release and distribution (S–M):** done: the .NET 8 updater (4.7.1), releases through GitHub Actions, CodeQL, Dependabot and UI tests in CI (#87). Left: code signing (SignPath or Azure Artifact Signing) and updating the GameBanana appeal.
- **Status (2026-11-04):** v4.7.0 shipped B1–B3 (except background modes), C1, C4–C6, all of D and G1–G3; 4.7.1 the .NET 8 updater; 4.7.2 catalog retries; 4.7.3 the Russian interface. #93 closed the CodeQL zip slip alert. A2–A4 were done in #61. **Suggested next step:** the real-game checks in A, the Russian review, then B4.
