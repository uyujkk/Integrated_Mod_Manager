# CHANGELOG / 更新日志

[中文说明](../README.zh-CN.md) | [English README](../../README.md) | [文档索引 / Documentation Index](../README.md) | [GitHub Releases](https://github.com/uyujkk/Integrated_Mod_Manager/releases)

本文档记录集成化 Mod 管理器的版本变化；未发布版本会单独标注。

This document records version changes in Integrated Mod Manager. Unpublished versions are marked separately.

## v5.2.1（正式版 / Stable）

在 EFF 仓库中下载 EFMI Mod 会自动转换为 EFF，选择文件和批量下载也是如此，不再另设按钮（需要转换插件）。修复切换仓库后，仓库页顶部的仓库名、“EFF / EFMI”菜单和 EFF 提示不刷新的问题。切换页面时旧页面淡出、新页面同时柔和升起，导航的选中条改为平滑滑动，并遵循“减少动态效果”设置。中文文档改用中文界面的截图。

In an EFF repository, a download of an EFMI Mod is converted to EFF by itself, also with Select File and in a batch, without a second button (needs the conversion plugin). Fixes the header of the Repositories page, which kept the name, the EFF / EFMI menu and the EFF notice of the previous repository after a switch. When pages change, the old one fades out while the new one rises gently, and the selection bar of the navigation glides; both follow Reduce motion. The Chinese documents now show the Chinese interface.

## v5.2.0（正式版 / Stable）

在线页可以把 EFMI Mod 一键下载并转换为 EFF，旧版插件转换的 Mod 可以批量重新转换并替换。大文件分段下载，连接停滞时自动更换，中断后从原处继续。给画面里的角色切换 EFF 预设时不再重建模型，角色不再消失（#310）。设置里新增“存储空间”，显示并清理备份和缓存。需要显卡的转换会等待游戏退出。批量重新转换和游戏运行时转换需要插件 0.4.0。

The Online page downloads an EFMI Mod and converts it to EFF with one click, and Mods converted by an earlier version of the plugin can be converted again and replaced in bulk. Large files come in parts, a stalled connection is replaced, and a download goes on where it ended. EFF presets for the character on screen no longer build the model again, so characters no longer disappear (#310). A new Storage section in the settings shows and cleans up backups and caches. Conversions that need the graphics card wait until the game is closed. Converting again in bulk and converting while the game runs need plugin 0.4.0.

## v5.1.1（正式版 / Stable）

修复下载新角色的 Mod 时不提议新建文件夹、默认放进仓库根目录的问题；根目录里的 Mod 不再被当成角色文件夹；一个文件夹里的多个独立 Mod 可以分别转换成 EFF Mod（需要插件 0.3.2）。

Fixes downloads for a new character that offered no new folder and went into the repository's root. A Mod in the root is no longer taken for a character's folder. Several separate Mods in one folder can each be converted to EFF (needs plugin 0.3.2).

## v5.1.0（正式版 / Stable）

终末地支持 EFF。新建“终末地 · EFF”仓库时可以安装和更新 EFF，换装、槽位、预设、搭配和浮窗都能用；默认和 EFMI 只用一边，启动前可以选 Vulkan 或 DX11。在线页标明 Mod 的加载方式，放错仓库会提醒。新增“插件”页，第一个插件把 EFMI Mod 转成 EFF 的，可以批量排队。复制方式停用 Mod 时保留改过的 .ini，更新 Mod 时副本一起换新。“下载”列表不再自己关掉（以上 #302）。滚动条不再压住按钮，在线页换分类时不再空白；在线页新增“EFF 专区”，可以设置每次以管理员身份启动，导航栏和按键列表默认收起（#304）。

EFF for Endfield. A new Endfield · EFF repository can install and update EFF; switching, slots, presets, outfits and the overlay work with it. By default only EFF or EFMI is in use, and the launch settings choose Vulkan or DX11. Online cards name the loader and warn before a Mod goes to the wrong repository. The new Plugins page starts with a plugin that converts EFMI Mods to EFF, also in a batch. Copies keep the .ini files you changed when a Mod is disabled and are renewed when it is updated. The Downloads list no longer closes itself (all #302). Scroll bars no longer cover buttons, and the Online page no longer goes blank when the category changes; it has an EFF zone, the manager can start as administrator every time, and the navigation and the key bindings start folded (#304).

## v5.0.0（正式版 / Stable）

在游戏里换 Mod。浮窗分成“模组”“预设”“快捷键”三页（#246），可以启用、停用、替换、逐个切换、恢复原皮和撤销，都用主窗口的检查、备份和撤销（#247、#250、#252、#254–#257），有收藏和最近使用（#260、#261）；只是快捷键相同的 Mod 直接切换（#275）。按住快捷键用轮盘选 Mod、搭配或 Mod 的预设（#272、#277、#292、#295），可以用鼠标侧键（#286）和可选的换装快捷键（#263）。换好后自动刷新游戏（目前只有终末地，#249、#276），可以让加载器缓存着色器（#291、#293）。角色搭配可以加图片、收藏和导出（#265–#267）；随机换装可以手动、定时、在启动时或角色出场时进行（#264、#269、#279、#280）。浮窗里可以应用组合预设（#248、#278），主窗口可以只恢复 Mod 或只恢复参数（#259）；状态槽位显示每一步，不再标为实验（#243–#245）。浮窗有四种风格（#282、#294）、迷你工具栏（#270）和悬浮球（#271），换显示器后仍看得见（#253），浅色主题也能透出游戏（#273）。角色识别先看名字，支持单字名和 HDR 显示器，可以锁定（#262、#285、#290）；终末地里按队伍栏的白圈认主控，不用框选，识别也更快，轮盘可以单独调不透明度，切回游戏时自动打开“发送”（#300）。发送按键不再限制频率（#287）。完整导览和功能搜索覆盖浮窗的每一处（#295），升级后第一次打开浮窗会显示四步说明（#298）。同一加载器文件夹一次只做一个改动（#251、#297）；修复浮窗关闭时的崩溃（#281）、关闭窗口后程序不结束（#289）、没有窗口的 XXMI（#284）、4.9.1 审查留下的三项 P2（#283）、小窗口布局（#288）和对话框文字颜色（#296）。

Switching Mods inside the game. The overlay has the pages Mods, Presets and Keys (#246) and enables, disables, replaces and steps through Mods, brings back the original look and undoes, all with the main window's checks, backups and undo (#247, #250, #252, #254–#257), with favourites and recent uses (#260, #261); Mods that only share shortcuts switch at once (#275). A wheel chooses a Mod, an outfit or a Mod's preset while a hotkey is held (#272, #277, #292, #295); side buttons of the mouse (#286) and optional hotkeys for the other actions (#263) work too. The game refreshes itself after a switch (Endfield only for now, #249, #276), and the loader can keep its compiled shaders (#291, #293). Outfits of a character can have pictures and stars and be exported (#265–#267); random Mods come by hand, on a timer, at the start or when a character comes into the field (#264, #269, #279, #280). The overlay applies combination presets (#248, #278), the main window can restore only Mods or only values (#259), and state slots show each step and are no longer experimental (#243–#245). The overlay has four styles (#282, #294), a mini toolbar (#270) and a ball (#271), stays in view when displays change (#253) and lets the game through in the light theme (#273). Character recognition reads the name first, knows names of one character, works on HDR displays and can be locked (#262, #285, #290); in Endfield the ring in the squad bar says who is controlled, with no region to select, looks are faster, the wheel has an opacity of its own, and input goes on when the game comes to the front (#300). Sent keys have no pause to keep (#287). The whole tour and the feature search know every part of the overlay (#295), and the first open after an upgrade shows four steps (#298). One change at a time per loader folder (#251, #297); fixes for a crash while the overlay closes (#281), an app that did not end with its window (#289), an XXMI without a window (#284), the three P2s left from the 4.9.1 review (#283), small windows (#288) and the colours of dialog texts (#296).

## v4.9.1（正式版 / Stable，重要安全更新 / Important security update）

重要安全更新，建议所有用户升级；没有新增功能。删除 Mod 只删确认过的那个文件夹，确认后被换掉或内容变了就什么都不删（#202）；角色文件夹是指向仓库外的链接时拒绝删除（#204）；删除失败时 Mod、链接和记录保持完整（#198）。撤销只处理目标文件夹的直接子文件夹（#190），目标经由已改指的链接到达时停止（#193），撤销前核对备份（#203），失败时逐项放回并说明放不回的内容在哪（#192、#204）。没有记录的同名文件夹要逐字节相同才算管理器的副本，4.9.0 及更早的认领记录会重新核对（#195、#200）；没能完全回滚的文件夹标为待复核，重启后仍受保护（#197、#200、#203）；槽位写入前确认部署的确实是这个 Mod（#197）。启动清理不再清空 `beta-shell.json`（#190），字段类型错误时改用备份、读不出时先保存副本，保存失败如实提示（#194、#203）。应用更新逐个文件回滚，没能全部还原时不提示已恢复（#191），新版运行后不因日志失败回滚（#196）；从 4.9.1 开始的更新先把还原记录写到磁盘，被打断后下次启动先还原，更新进行中再次打开会提示等待，新版窗口打开后才算成功（#204）；Setup 覆盖安装不再误删程序文件（#201）。另有角色改名、终末地适配、封面导入、更新页、热重载、名称识别等修复（#191、#198、#200、#202、#203）。从 4.9.0 在应用内更新时仍由 4.9.0 的更新器执行，请不要中途关机。见 [v4.9.1](v4.9.1.md)。

An important security update; we recommend that everyone upgrades. No new features. Deleting a Mod deletes only the folder you confirmed and nothing if it was swapped or changed since (#202); a Mod in a character folder that links outside the repository is not deleted (#204); a failed delete keeps the Mod, its links and records whole (#198). Undo touches only folders directly in the target folder (#190), stops when the target is reached through a link that now points elsewhere (#193), checks the backup first (#203), and on failure puts folders back one by one and says where any it could not put back are (#192, #204). An unrecorded same-named folder counts as the manager's copy only when it is identical byte for byte, and claims made by 4.9.0 and earlier are checked again (#195, #200); folders a rollback could not put back are marked for review and stay protected after a restart (#197, #200, #203); slots are written only after checking the deployment is this Mod (#197). Startup cleanup no longer empties `beta-shell.json` (#190); a field of the wrong type falls back to a backup, an unreadable file is kept as a copy, and failed saves are reported (#194, #203). App updates roll back file by file and do not claim a restore that did not happen (#191), and a running new version is not rolled back over a log (#196); updates from 4.9.1 on write what to put back before changing files, are put back on the next start when cut off, ask you to wait when opened mid-update, and count as done only once the new window opens (#204); Setup no longer deletes program files when installing over an install (#201). Further fixes for character renames, the Endfield setup, cover import, the Updates page, hot reload and name reading (#191, #198, #200, #202, #203). Updating from 4.9.0 in the app still runs 4.9.0's updater: do not shut down during it. See [v4.9.1](v4.9.1.md).

## v4.9.0（正式版 / Stable）

浮窗新增角色识别（#187，新功能，尚未在真实游戏中核对）：每 0.7 秒截取框选区域（优先 DXGI Desktop Duplication），和每个角色最多 6 张参考图比较，没有把握时用 Windows 自带的文字识别读出角色名，连续 3 次一致才切换；浮窗有“自动识别角色”开关、状态行和“记住当前角色”，独占全屏截不到画面或缺中文文字识别时会说明。浮窗显示图片时加宽到至少 580，槽位卡片 150×200，新截的预设图片为 1280 像素、质量 90；第一次打开有导览并标注核心和常用功能，显示和收起时淡入淡出。功能搜索标注核心和常用功能，搜索框旁新增“收起”按钮，“全部功能”关闭时收回左下角（#187）。Mod 预览图不再误用 INI 引用的贴图，在线安装最多保存 8 张展示图，没有预览图的本地 Mod 可以从 GameBanana 下载，多张预览图可以切换并“设为封面”（#183）。已追踪 Mod 每次最多 25 个一起检查更新，遇到限流只重试一次且不记录被截断的检查时间（#184）。分类文件夹不再妨碍自动创建角色文件夹，3:1 的多数语言决定命名；新压缩包最多去掉 4 层单文件夹包装，更新时保持原来的深度（#185）。感谢 RedContritio 贡献 #183、#184 和 #185。见 [v4.9.0](v4.9.0.md)。

The overlay can recognise characters (#187; new, not yet checked in a real game): every 0.7 seconds it captures the chosen region (through DXGI Desktop Duplication when possible), compares it with up to 6 reference pictures per character and, without a confident match, reads the name with Windows' own text recognition; three equal results in a row switch. The overlay has a Recognise character switch, a status line and Remember character, and explains when an exclusive full-screen game cannot be captured or Chinese text recognition is missing. With pictures the overlay widens to at least 580, slot cards are 150×200, and new preset pictures are 1280 pixels at quality 90; the first open shows a tour that marks core and common features, and the overlay fades when shown and hidden. Feature search marks core and common features, has a Close button beside the search box, and the All features screen closes into the bottom-left corner (#187). Mod previews no longer pick up textures referenced by INI files, an online install keeps up to 8 screenshots, a local Mod without a preview can fetch them from GameBanana, and several previews can be browsed with Set as cover (#183). Tracked Mods are checked for updates 25 at a time, a rate limit is retried once, and a check cut short does not record its time (#184). Category folders no longer stop character folders from being created automatically and a 3:1 majority decides the naming language; new archives lose up to 4 levels of single-folder wrapping while updates keep their depth (#185). Thanks to RedContritio for #183, #184 and #185. See [v4.9.0](v4.9.0.md).

## v4.8.11（正式版 / Stable）

在线页更流畅（#179）：请求使用压缩，连接 10 秒连不上就放弃，连接最多复用 2 分钟，改代理后立即换新连接；图片同时最多下载 6 张，详情大图优先，最近显示过的图片留在内存里；压缩包下载 45 秒收不到数据就结束；第一次没有角色名单缓存时最多等 8 秒，让角色先显示中文名。Mod 详情先显示原文、译文随后替换，翻译服务超时、连不上或拒绝访问时第一次失败就停止，本次运行里翻译过的内容会记住（#180）。后台下载时仓库页保持可用，下载完成不会跳到它的角色，角色列表停在原来的位置（#175）；下载未完成时，重命名它的角色、删除或部署正在解压的 Mod 会被拒绝，恢复安装备份后角色列表保持可点击（#177）。同时启用多个共用 `merged.ini` 这类通用文件名的 3DMigoto Mod 不再误报冲突（#174）。终末地仓库新增只读的 Mod 兼容性检查，列出需要更新 EFMI 或 XXMI DLL、使用旧匹配写法或缺少 RabbitFX 的 Mod（#173）。设置文件被其他程序短暂占用时，保存会重试（#176）。感谢 RedContritio 贡献 #174、#175、#179 和 #180。见 [v4.8.11](v4.8.11.md)。

The Online page is smoother (#179): requests use compression, a connection that cannot be made in 10 seconds is given up, connections are reused for at most 2 minutes and replaced at once after a proxy change; at most 6 images download at once with the large preview in details first, and recent images stay in memory; an archive download that receives nothing for 45 seconds fails; the first time without cached character lists the page waits up to 8 seconds so characters show translated names. Mod details show the original text first and the translation replaces it; when the translation service times out, cannot be reached or refuses access, the first failure stops the rest, and translations from the same session are remembered (#180). The Repositories page stays usable during background downloads, a finished download no longer jumps to its character, and the character list keeps its scroll position (#175); while a download is unfinished, renaming its character or deleting or deploying a Mod that is still being extracted is refused, and the character list stays clickable after restoring an install backup (#177). Several 3DMigoto Mods that share generic file names such as `merged.ini` no longer report false conflicts (#174). Endfield repositories get a read-only Mod compatibility check that lists Mods needing a newer EFMI or XXMI DLL, using the old matching form or missing RabbitFX (#173). A settings save retries when another program has the file open for a moment (#176). Thanks to RedContritio for #174, #175, #179 and #180. See [v4.8.11](v4.8.11.md).

## v4.8.10 — 2026-12-04（正式版 / Stable）

设置里新增“网络”分组（#169、#170）：“使用系统代理”（默认，和以前一样）、“使用此代理”（`http://地址:端口` 或 `socks5://地址:端口`，必须写端口，不支持用户名和密码）或“不使用代理”。适用于在线页和图片、软件更新、角色列表、翻译和 Mod 下载，从下一次请求起生效；本机地址不经过手动填写的代理；GameBanana 页面在下次打开时采用。“测试连接”同时连接 GitHub、GameBanana 和终末地官网，显示用时或失败原因。诊断报告只记录选了哪一项。发布流程直接生成 `SHA256SUMS.txt`（#168），界面测试分三部分并行运行（#171）。见 [v4.8.10](v4.8.10.md)。

Settings has a Network group (#169, #170): Use the system proxy (the default, as before), Use this proxy (`http://host:port` or `socks5://host:port`, port required, no user name or password) or No proxy. It covers the Online page and its images, app updates, character lists, translations and Mod downloads and applies from the next request; local addresses never go through a typed proxy; the GameBanana page uses it the next time it opens. Test connection tries GitHub, GameBanana and the official Endfield site at once and shows the time or the reason for each. The diagnostics report records only which option is chosen. The release workflow writes `SHA256SUMS.txt` itself (#168), and the UI tests run in three parallel parts (#171). See [v4.8.10](v4.8.10.md).

## v4.8.9 — 2026-12-02（正式版 / Stable）

在线页的“按更新时间排序”改用 GameBanana 的“最近修改”顺序，不再漏掉 Mod，并按卡片上的日期排列；终末地的角色列表补上小刻和米米诺，缓存的名单会补上内置名单新加的角色；“按角色浏览”旁的 A–Z 按名称排序角色，收藏仍在最前；角色栏里重复的“全部 Skins”去掉了（#166）。GameBanana 把绝区零的三个角色放进一个分组后，角色列表只剩这三个角色的分类，现在分组和普通分类都会读。发布页的校验值合并成一个 `SHA256SUMS.txt`（#168）。见 [v4.8.9](v4.8.9.md)。

Sort by updated time on the Online page uses GameBanana's latest-modified order, so it no longer leaves Mods out and follows the card dates; Endfield's character list gains Kay and Mimino, and a cached list picks up characters added to the built-in one; A–Z beside Browse by character sorts the characters by name with favorites first; the rail's duplicate All Skins entry is gone (#166). After GameBanana grouped three Zenless Zone Zero characters, the character list held only those three categories; groups and plain categories are now both read. The release lists every download's SHA-256 in one `SHA256SUMS.txt` (#168). See [v4.8.9](v4.8.9.md).

## v4.8.8 — 2026-11-30（正式版 / Stable）

新增 exe 安装版（#163）：只为当前账户安装，不需要管理员权限，默认装在 `%LOCALAPPDATA%\Programs`，不能装在 Program Files 或 Windows 目录下；装在旧版本上会删掉新版本不再带的程序文件；缺少 .NET 8 时提示下载；卸载时删除程序文件（包括软件内更新带来的），保留用户数据。ZIP 从 46.5 MB 减到约 38 MB，只带“开始使用”指南、许可说明和本版更新说明。滚动区域有内容的一边柔和渐隐，页面和视图切换有 Windows 11 式的淡入上移，变宽的滚动条有浅色轨道，在线列表较宽的行把统计数字排成对齐的列（#162）。见 [v4.8.8](v4.8.8.md)。

An exe installer (#163): per-user, no administrator rights, `%LOCALAPPDATA%\Programs` by default, refuses Program Files and Windows; installing over an older version removes program files the new one no longer has; asks for .NET 8 when it is missing; uninstalling removes program files (including ones in-app updates added) and keeps the user's data. The ZIP shrinks from 46.5 MB to about 38 MB and carries only the start guide, the licensing notes and the current release notes. Scrolling areas fade at an edge with more content, pages and views get a Windows 11 fade-and-rise entrance, widened scroll bars get a light track, and wide Online rows line up their stats in columns (#162). See [v4.8.8](v4.8.8.md).

## v4.8.7 — 2026-11-27（正式版 / Stable）

功能搜索的磁贴改成 Windows 11 风格（#160）：保留开始屏幕式布局，磁贴是半透明的卡片，背景是一层亚克力，后面的页面模糊地透出来；按 Ctrl+K 后背景从左下角展开，磁贴一列一列地滑入（合成线程动画，启动后空闲时提前建好磁贴）。一个功能第一次选中时带你看位置，之后再选就直接使用（按下按钮、展开分组或下拉列表、切换视图），会改动数据或开关的功能只移焦点。Tab / Shift+Tab 在分组之间切换。指引框等折叠分组展开完再画，并跟着页面滚动和布局变化移动。见 [v4.8.7](v4.8.7.md)。

The feature search gets Windows 11 tiles (#160): it keeps the start-screen layout, with translucent cards over an acrylic backdrop that shows the page blurred; after Ctrl+K the backdrop spreads from the bottom-left and the tiles slide in column by column (composition animations; the tiles are built ahead of time while the window is idle). The first pick of a feature shows where it is; after that a pick uses it (presses the button, opens the group or list, switches the view), and features that change data or flip a switch only get the focus. Tab and Shift+Tab move between groups. The guide ring waits until a folded group has opened and follows the place as the page scrolls or changes. See [v4.8.7](v4.8.7.md).

## v4.8.6 — 2026-11-26（正式版 / Stable）

功能更好找（#157）：原来只能右键的操作有了按钮（选中角色后的头像、重命名、打开文件夹和“可同时启用多个”；状态槽位的更新和重命名；在线页的“加入稍后下载”“收藏作者”和作者作品；更新页每行的“打开文件夹”）。搜索（Ctrl+K）知道 82 个功能和它们的位置，可用名字、位置或别的说法搜到；“详细”（默认）像开始屏幕一样按页面排成磁贴，选中就切到对应页面并框出位置，“简略”只列页面和命令。仪表板的“上手清单”取代了三步引导弹窗；每页第一次打开时有一条提示；标题栏的 ? 打开当前页的使用说明。见 [v4.8.6](v4.8.6.md)。

Features are easier to find (#157): actions that were only in right-click menus have buttons (the selected character's avatar, rename, folder and Several at once; state slot update and rename; save for later, save author and the author's works on the Online page; an open-folder button on each Updates row). The search (Ctrl+K) knows 82 features with where they are, found by name, place or another word; Detailed (the default) shows them as a start screen of tiles grouped by page, and picking one opens the page and outlines the place, while Brief lists pages and commands. The dashboard's First steps card replaces the three-step tips popup; each page shows one tip the first time; the ? in the title bar opens the guide for the page. See [v4.8.6](v4.8.6.md).

## v4.8.5 — 2026-11-25（正式版 / Stable）

用目录联接部署的 Mod 可以正常关闭：4.8.0 加入的重叠检查不再解析管理器自己建的联接，移除时只删除联接，同名但指向别处的链接会先询问（#155，修复 #154）。仓库路径本身经过联接或符号链接时，关闭 Mod、同角色切换和组合预设都能认出管理器自己的链接（#155）。Windows App SDK 更新到 1.7.260224002（#153）。见 [v4.8.5](v4.8.5.md)。

Mods deployed with directory junctions can be turned off again: the overlap check added in 4.8.0 no longer follows the manager's own junction, removing one deletes only the junction, and a same-named link that points elsewhere asks first (#155, fixing #154). When the repository path itself goes through a junction or symbolic link, turning Mods off, switching Mods for the same character and combination presets recognise the manager's own links (#155). The Windows App SDK moves to 1.7.260224002 (#153). See [v4.8.5](v4.8.5.md).

## v4.8.4 — 2026-11-24（正式版 / Stable）

在线页的筛选显示成搜索框下方的一行标签：当前页的匹配数量，每个筛选一个可以单独移除的标签，以及同时恢复分类和排序的“全部清除”。筛选、作者与收藏、下载选项按钮写明用途，排序不是按热度时有提示，工具栏和翻页按钮都有提示文字和读屏名称。子分类显示为标签，放不下时出现 ‹ › 箭头，窗口较窄时分类收进下拉菜单（#151）。见 [v4.8.4](v4.8.4.md)。

The Online page shows its filters as a row under the search box: the match count on the page, one chip per filter that can be removed on its own, and Clear all, which also resets the category and the sort. The Show, Authors & saved and Download options buttons say what they do, the sort box shows when it isn't on hotness, and every toolbar and paging button has a tooltip and an accessible name. Subcategories are chips with ‹ › arrows when they overflow, and a narrow window folds the categories into a drop-down (#151). See [v4.8.4](v4.8.4.md).

## v4.8.3 — 2026-11-23（正式版 / Stable）

Mod 工作区和在线页改为第一次打开时才创建，停在其他页面时启动更快，第一次打开 Mod 工作区时稍慢（#141–#149）。开发者工具重新制作，随每次发布作为单独的 ZIP 提供，可以从“设置 → 诊断与问题报告”和命令面板打开（#139）。安装、下载、预设、状态槽位、快捷键、浮窗、更新、托盘和命令面板从主窗口拆成独立的部分，数据格式不变，每一步都先用新的界面测试固定行为（#141–#149）。软件结构文档更新（#137）。见 [v4.8.3](v4.8.3.md)。

The Mod workspace and the Online page are created the first time they are opened, so the app starts faster on other pages and the first visit to the Mod workspace is a little slower (#141–#149). The Developer Tools are rebuilt and ship as a separate ZIP with every release; they open from Settings → Diagnostics and Issue Report and from the command palette (#139). Installing, downloads, presets, state slots, shortcuts, the overlay, updates, the tray and the command palette moved out of the main window into their own parts with no data format changes, each move pinned first by new UI tests (#141–#149). The software structure docs are up to date (#137). See [v4.8.3](v4.8.3.md).

## v4.8.2 — 2026-11-16（正式版 / Stable）

游戏内浮窗重新设计：可以拖动的标题栏和状态圆点，在浮窗里选择目标窗口和开关发送，键帽式按键，高度跟随内容、可调大小、按显示器记住位置并贴边，⋯ 菜单，跟随应用主题，读取结果收进状态图标（#134）。在线页可以在管理器里打开 Mod 的 GameBanana 页面点赞，设置里可以清除这份登录（#129、#132）。设置页展开卡片时分组不再跳动，“新功能”和更新说明新增 Discord 按钮，切页更快（#135）。见 [v4.8.2](v4.8.2.md)。

Redesigns the in-game overlay: a title bar you can drag with a status dot, the target window and a send switch in the overlay, key caps, a height that follows the content, resizing, a place remembered per display with edge snapping, a ⋯ menu, the app's theme, and read results behind a status icon (#134). The Online page can open a Mod's GameBanana page inside the manager to like it, and Settings can clear that sign-in (#129, #132). Settings groups no longer jump when a card opens, What's New and the release notes get a Discord button, and page switching is faster (#135). See [v4.8.2](v4.8.2.md).

## v4.8.1 — 2026-11-11（正式版 / Stable）

在线页支持 GameBanana 一级分类和子分类，以及跨页点赞、下载量和更新时间排序。修复在线页重复加载导致的无响应，以及 Windows 11 拖拽最大化黑屏，减少切页时的重复刷新。见 [v4.8.1](v4.8.1.md)。

Adds GameBanana category and subcategory browsing and sorting across pages by likes, downloads, and last updated. Fixes an Online reload loop and a black area after drag-to-maximize on Windows 11. Reduces redundant work on page switches. See [v4.8.1](v4.8.1.md).

## v4.8.0 — 2026-11-10（正式版 / Stable）

重新设计整个界面：导航栏和标题栏搜索、卡片式的仪表盘与设置、带命令栏和可调分栏的 Mod 工作区、带抽屉和清晰状态的在线页、分成三个视图的更新页、一列卡片的快捷键页，以及写明动作、危险操作用红色按钮的对话框；启动快约 80–120 毫秒。修复 4.7.3 及更早版本中可能误删文件或留下失效链接的五个问题：源和目标重叠时开关单个 Mod（#105）、启动时清理预设图片进入目录联接（#106）、加载器文件夹不可用时删除 Mod（#109）、复制模式恢复组合预设删除同名文件夹（#107）、重命名角色后链接和保存的路径失效（#108）。见 [v4.8.0](v4.8.0.md)。

Redesigns the whole interface: a navigation pane and title-bar search, the Dashboard and Settings as cards, a Mod workspace with a command bar and resizable columns, an Online page with a drawer and clear states, an Updates page in three views, Shortcuts as one column of cards, and dialogs whose buttons name their action, with red buttons for destructive ones; starts about 80–120 ms faster. Fixes five problems in 4.7.3 and earlier that could delete the wrong files or leave broken links: turning a single Mod on or off when source and target overlap (#105), the startup preset picture cleanup following a junction (#106), deleting a Mod while the loader folder is unavailable (#109), copy-mode preset restores deleting a same-named folder (#107), and links and saved paths left behind by a character rename (#108). See [v4.8.0](v4.8.0.md).

## v4.7.3 — 2026-11-04（正式版 / Stable）

界面新增俄语：在“设置 → 语言”中选择“Русский”，系统语言为俄语的新安装会默认使用它。界面语言改为每种语言一个文件，以后添加语言不用改代码。见 [v4.7.3](v4.7.3.md)。

The interface is available in Russian: choose "Русский" under Settings → Language, and a first install on a Russian system uses it. UI languages are now one file each, so adding a language needs no code changes. See [v4.7.3](v4.7.3.md).

## v4.7.2 — 2026-11-03（正式版 / Stable）

修复原神、星铁、绝区零的在线角色列表有时加载不出来：角色目录请求最多等 20 秒，超时或网络出错时重试一次；没填 Wiki 地址的仓库改用游戏内置 Wiki；失败写入错误日志。见 [v4.7.2](v4.7.2.md)。

Fixes Genshin, Star Rail and ZZZ online character lists that sometimes failed to load: character catalog requests time out after 20 seconds and are retried once; repositories without a wiki address use the game's built-in wiki; failures are logged. See [v4.7.2](v4.7.2.md).

## v4.7.1 — 2026-11-03（正式版 / Stable）

更新器改用 .NET 8 构建，不再被几家杀毒引擎误报为病毒（VirusTotal 从 5/71 降到 1/70），并且只需要主程序同样需要的 .NET 8 运行时；4.7 文档更新。功能与 4.7.0 相同。见 [v4.7.1](v4.7.1.md)。

The updater is built with .NET 8, so several antivirus engines no longer flag it as malware (VirusTotal 5/71 down to 1/70), and it needs only the .NET 8 runtime the app already needs; 4.7 docs updated. Features are the same as 4.7.0. See [v4.7.1](v4.7.1.md).

## v4.7.0 — 2026-11-03（正式版 / Stable）

预设图片与图片切换；浮窗底板、紧凑布局、鼠标穿透、外观预设和自动对比度；不含 Mod 文件的方案分享；首次安装按系统语言选语言并选择游戏，其他游戏通过 XXMI 启动；每个 Mod 的“默认”槽位；批量操作（含导出组合包）；修复切换空源目录仓库时退出、管理员权限下无法选文件，以及无法确认加载器链接时仍删除 Mod。取代本地预览 v4.7.0-preview.1。见 [v4.7.0](v4.7.0.md)。

Preset pictures and pick by picture; overlay backing, compact view, click-through, looks and automatic contrast; sharing a preset without Mod files; first install picks the language and the game, and other games start through XXMI; a Default slot for every Mod; batch actions, including bundle export; fixes for switching to a repository without a source folder, elevated file dialogs, and deleting a Mod whose loader links cannot be checked. Replaces the local preview v4.7.0-preview.1. See [v4.7.0](v4.7.0.md).

## v4.7.0-preview.1 — 2026-11-03（预览版 / Pre-release）

预设图片、框选角色与图片切换；浮窗底板、紧凑布局、鼠标穿透和外观预设；首次安装按系统语言选语言并选择游戏，其他游戏通过 XXMI 启动；每个 Mod 的“默认”槽位；保存槽位略过菜单状态、调整自动保存间隔；批量操作；修复切换空源目录仓库时退出和管理员权限下无法选文件。见 [v4.7.0-preview.1](v4.7.0-preview.1.md)。

Preset pictures, character framing and pick by picture; overlay backing, compact view, click-through and looks; first install picks the language and the game, and other games start through XXMI; a Default slot for every Mod; slot saves leave out menu state, and the loader auto-save interval can be set; batch actions; fixes for switching to a repository without a source folder and for elevated file dialogs. See [v4.7.0-preview.1](v4.7.0-preview.1.md).

## v4.6.1 — 2026-10-29（正式版 / Stable）

新 Mod 自动获得“默认”槽位；浮窗保存时加载器没有新写入，可以选择读取现有文件；设置页新增反馈 QQ 群；修复快捷操作、部署按钮、按键数量、设置页、快捷键页和更新页的排版与显示问题。见 [v4.6.1](v4.6.1.md)。

New Mods get a "Default" slot; when the loader writes nothing new, the overlay lets you save from the existing file; Settings lists the feedback QQ group; layout and display fixes for quick actions, the deploy button, key counts, Settings, Shortcuts and Updates. See [v4.6.1](v4.6.1.md).

## v4.6.0 — 2026-10-27（正式版 / Stable）

重新设计全部页面：可折叠导航、Ctrl+K 命令面板与侧栏下载入口；总览、Mod 仓库、在线、快捷键、更新和设置页的新布局；更新页不再整体滚动，已追踪 Mod 与下载历史改为可筛选的紧凑列表。本地预览版不再把软件更新设置保存为关闭。见 [v4.6.0](v4.6.0.md)。

Every page redesigned: collapsible navigation, a Ctrl+K command palette and downloads in the navigation; new layouts for the dashboard, Mod repository, online, shortcuts, updates and settings pages; the Updates page no longer scrolls, with filterable compact lists for tracked Mods and download history. Local preview builds no longer save the app update settings as off. See [v4.6.0](v4.6.0.md).

## v4.5.2 — 2026-10-26（正式版 / Stable）

浮窗保存预设前自动发送 F10 并等待写入；新增浮窗刷新；多按键 Mod 提速；变体导入改为中性名称并标为待验证，链接部署、恢复到加载器和组合预设去掉实验标记；源码整理为 src/、tests/、tools/。取代本地预览 v4.5.2-preview.1。见 [v4.5.2](v4.5.2.md)。

The overlay sends F10 and waits for the write before saving presets; overlay refresh; faster Mods with many bindings; variant import renamed and marked unverified, and directory links, loader state restore and combination presets no longer experimental; source moved to src/, tests/, tools/. Supersedes the local preview v4.5.2-preview.1. See [v4.5.2](v4.5.2.md).

## v4.5.1 — 2026-10-23（正式版 / Stable）

可以在置顶浮窗中命名并保存单 Mod 预设（保存为该 Mod 的状态槽位）。见 [v4.5.1](v4.5.1.md)。

Name and save a single-Mod preset from the overlay, as one of that Mod's state slots. See [v4.5.1](v4.5.1.md).

## v4.5.0 — 2026-10-23（正式版 / Stable）

新增角色文件夹头像（新角色一天内自动加入）、每个角色同时启用多个 Mod、单 Mod 状态槽位变体（写入 Mod 默认值、导入变体文件（待验证）、整份 `d3dx_user.ini` 快照）、实验性的 F10 热应用与浮窗槽位切换、自动识别游戏窗口，以及最大化后按比例还原。不再在启动时弹出旧的终末地启动升级引导。中文与英文分开见 [v4.5.0](v4.5.0.md)。

Add character folder avatars (new characters within a day), several Mods per character, single-Mod state slot variants (Mod default writes, variant file import (unverified), whole `d3dx_user.ini` snapshots), experimental F10 hot apply with overlay slot switching, automatic game window selection, and proportional restore from maximized. The old Endfield launch upgrade prompt no longer appears at startup. Separate Chinese and English notes: [v4.5.0](v4.5.0.md).

## v4.4.0 — 2026-10-22（正式版 / Stable）

新增 Mod 快捷键面板与置顶浮窗：读取 INI 按键绑定，点击发送到游戏，支持跟随出场角色和浮窗内保存预设。修复更新后预览图丢失（#14）和更新器超长路径（#16），下载时可按需创建角色文件夹（#6），加快在线浏览并整理 Mod 更新页。中文与英文分开见 [v4.4.0](v4.4.0.md)。

Add the Mod shortcut panel and always-on-top overlay: read INI key bindings, click to send them to the game, follow the active character and save presets from the overlay. Keep preview images after updates (#14), support long paths in the updater (#16), create character folders on download (#6), speed up online browsing and tidy the Mod updates page. Separate Chinese and English notes: [v4.4.0](v4.4.0.md).

## v4.3.1 — 2026-10-21（正式版 / Stable）

修复 Mod 更新频率切换后崩溃；新增更新弹窗、下载并替换和旧版备份，保护并发修改并阻止中断替换重放。完整包含 4.3 功能，中文与英文分开见 [v4.3.1](v4.3.1.md)。

Fix Mod update interval crashes; add update notifications and backed-up download-and-replace, protect later edits and prevent unsafe replay. Includes the 4.3 changes. Separate Chinese and English notes: [v4.3.1](v4.3.1.md).

## v4.3.0 — 2026-10-21（已撤出正式更新通道 / Withdrawn from stable updates）

内置终末地启动、INI 冲突提示、联接和压缩包导入修复，以及单实例与界面异常保护；恢复正式版软件更新检查。发布包整体按 AGPL-3.0-only 分发。完整双语更新及已知问题见 [v4.3.0](v4.3.0.md)。

Integrated Endfield launch, INI conflict warnings, link and archive-import fixes, single-instance handling and UI exception reporting; stable app-update checks restored. Packages are AGPL-3.0-only as a whole. See [v4.3.0](v4.3.0.md).

## v4.3.0-preview.1 — 2026-10-21（预发布 / Prerelease）

开发预览版，关闭软件自身自动更新；发布包整体按 AGPL-3.0-only 分发。详见 [v4.3.0-preview.1](v4.3.0-preview.1.md)。Development preview with application self-update off; the package as a whole is AGPL-3.0-only.


- 同一安装目录只运行一个实例；再次启动会恢复并前置已有窗口（含托盘隐藏状态），不同安装目录仍可并存。
- 所有异步界面操作的意外异常会记录调用栈并提示，不再直接导致程序退出；记录后台任务中未观察到的异常；`app-errors.log` 超过 1 MB 自动轮转。
- 安装前冲突检测新增 INI 层检查：提示与已启用 Mod 覆盖相同 `TextureOverride`/`ShaderOverride` 哈希（考虑 `match_first_index`）或绑定相同快捷键的情况；跳过 `DISABLED` 文件与目录，尊重 `match_priority`/`allow_duplicate_hash`。仅作提示，不阻止部署。
- 终末地启动内置到管理器：不再单独下载 EndfieldBridge，也不再经过 cmd 和桥接窗口，“运行启动器”只弹一次 UAC。改用 .NET 8 运行时；官方 `Games.exe` 签名在持有文件句柄期间只校验一次，并缓存上次通过校验的文件。新增原生“终末地启动设置”页：可检测配置，读取、适配、恢复 EFMI，打开启动日志；自动迁移旧桥接器的设置与 EFMI 恢复点。
- 许可证：启动组件以 AGPL-3.0-only 授权，包含它的发布包整体按 AGPL-3.0-only 分发；其他源码文件仍为 MIT，v4.2.0 及之前的版本不变。见 [LICENSING.md](../LICENSING.md)。
- 删除 Mod 时一并移除加载目录中指向它的联接（只移除联接本身）。源目录被删除、改名或移动后留下的失效联接不再导致安装时提示“无法检查所选 Mod 的目录或链接”：冲突检查会跳过它们，部署前列出并可一键清理，不会按相似名称自动关联（#10）。
- 导入压缩包时，每个压缩包都安装为一个独立的 Mod 文件夹：根目录直接放文件的压缩包会自动建立文件夹，已有单个顶层文件夹的不再多套一层；同名文件夹不合并、不覆盖；在临时名称下组装后一次改名，取消或失败不留半成品。修复“导入压缩包”按钮把文件直接解压进角色目录，以及仓库不在系统盘时拖放导入失败的问题。在线下载同样不再多套一层（#11）。
- The Endfield launch is built into the manager: no separate EndfieldBridge download, no cmd shim or bridge window, and one UAC prompt for Run Launcher. Uses the .NET 8 runtime; the official `Games.exe` signature is verified once while its handle is held, and the last verified file is cached. A native Endfield launch settings page offers checks, EFMI import / setup / restore and the launch log, and migrates settings and the EFMI restore point from the old bridge.
- Licensing: the launch component is AGPL-3.0-only and release packages that include it are distributed as a whole under AGPL-3.0-only. Other source files remain MIT, and v4.2.0 and earlier are unchanged. See [LICENSING.md](../LICENSING.md).
- One instance per install directory; a second launch restores and focuses the running window (including from the tray). Separate install directories can still run side by side.
- Unexpected exceptions in async UI actions are logged with a stack trace and reported instead of closing the app; unobserved background task exceptions are recorded; `app-errors.log` rotates at 1 MB.
- The pre-install conflict check now also compares INI files: shared `TextureOverride`/`ShaderOverride` hashes (aware of `match_first_index`) and shared shortcuts with enabled Mods. `DISABLED` files and folders are skipped and `match_priority`/`allow_duplicate_hash` are honoured. Advisory only; deployment is never blocked.
- Deleting a Mod also removes the loader links that point to it (only the links). Links left behind after a source was deleted, renamed or moved no longer cause "Could not inspect the selected mod directory or links" on install: conflict checks skip them, and deployment lists them with a one-click cleanup. Similar names are never linked automatically (#10).
- Every imported archive becomes exactly one Mod folder: archives with files at the root get a folder, archives with a single top-level folder are no longer nested again, existing folders are never merged or overwritten, and the folder is assembled under a staging name and renamed in one step, so cancellations and failures leave nothing half-written. Fixes Import Archive extracting files straight into the character folder and drag-and-drop imports failing when the repository is not on the system drive. Online downloads are no longer nested twice either (#11).

## v4.2.0 — 2026-10-18

- 下载不再重置浏览位置，按仓库保存和恢复浏览进度。
- 新增作者管理、稍后下载批量清单、本地批量标签与保存筛选。
- 完善并发下载、取消重试、旧库导入与中断恢复、缓存与本地诊断。
- 统一正式版版本号并恢复遵循用户偏好的应用更新检查。
- 详情页原生闪退根因仍未确认；完整升级说明和限制见 [v4.2.0](v4.2.0.md)。

## v4.1.1 - 可选启动桥接 / Optional Launch Bridge (2026-10-15)

- 新增可选 EndfieldBridge 下载引导与仓库级启动选择；默认不勾选风险确认，原有加载器路径保留。
- 固定版本下载、SHA-256 校验与安全解压；取消或失败不启用，保留独立桥接的许可证、来源和对应源码入口。
- 首次打开配置而非启动游戏；提示账号风险、XXMI 授权以及切回原启动链前恢复 EFMI 的要求。
- Added an optional EndfieldBridge offer and per-repository launch choice, with explicit risk consent and the original loader path preserved.
- Pinned downloads, SHA-256 verification and bounded extraction; failures do not enable the bridge. Its license, notices and source link remain included.
- First use opens configuration, not the game. Documented account risk, XXMI authorization and EFMI restoration before switching back.

[使用与风险](../guides/zh-CN/终末地启动.md) / [Usage and risks](../guides/en/Endfield-Launch.md)

## v4.1.0 - 组合包与体验优化 / Portable Bundles and Usability (2026-10-07)

- 导出已保存组合、Mod 文件与数值状态，预览安装组合包；相同文件复用，冲突内容不覆盖。
- 优化仓库扫描与列表刷新；完善在线下载取消、安装状态刷新，修复预览和头像显示。
- 短窗口设置按宽度及高度切换分区布局，避免下方模块被挤压裁切。
- 测试依赖集中管理、开发说明精简，保留安全测试与历史验证记录。
- Export saved combinations, Mod files and numeric state; preview installation, reuse identical files and reject conflicts.
- Improved scanning, list refresh, download cancellation and installed-state refresh; repaired preview/avatar rendering.
- Settings considers both width and height, using sections when the overview cannot fit.
- Consolidated test dependencies and documentation without removing safety tests or historical evidence.

[Release notes / 更新说明](./v4.1.0.md)

## v4.0.0 - 仓库工作台 / Repository Workspace（正式版 / Stable, 2026-10-05）

- 默认仓库改为文件列表工作台，可切换封面视图；角色、Mod、详情与部署操作分区排列。
- 新增独立的组合预设工作区，展示组合成员和保存的参数数量，集中管理新建、更新与恢复。
- 延续 Beta 的组合和状态恢复：先恢复已识别部署，再回写匹配的 `d3dx_user.ini` 参数，不修改 Mod INI。
- 改善宽屏及窄窗口排版；列表和成员在各自模块内滚动，窄窗口通过详情入口查看预览、快捷键和状态槽位。
- 保留旧仓库、配置方案和状态槽位；更新器按主程序 ZIP 精确配对 SHA-256 校验附件。
- 底部状态栏改为单行，空闲隐藏进度条，长路径提供完整提示；修复视图切换及封面首屏布局异常。
- 正式版重新接入软件更新；4.0-beta 仍保留为独立预发布。自动化验证为 325 项测试。
- Files is the default repository view, with a switchable cover gallery and clearer character, Mod, details, and deployment sections.
- A dedicated Combination Presets workspace shows members and saved-value counts, with create, update, and restore actions.
- Preset restoration keeps the Beta behavior: restore recognized deployments, then matching `d3dx_user.ini` values; Mod INIs are not rewritten.
- Wide and narrow layouts use panel-local scrolling. Narrow windows retain a Details entry for previews, shortcuts, and state slots.
- Existing repositories, profiles, and state slots remain supported. The updater pairs the main ZIP with its matching SHA-256 sidecar.
- The single-line status bar hides idle progress and provides full-path tooltips; view-switching and initial cover-viewport layout issues were fixed.
- Stable-channel app updates are enabled again. The separate 4.0-beta prerelease is retained. Automated verification includes 325 tests.

详见 / See [v4.0.0](./v4.0.0.md)、[升级指南 / Upgrade Guide](../guides/archive/Upgrade-v4.0.en.md)。

## v4.0-beta - Mod 组合与状态预设 / Mod Combination and State Presets

- 保存多 Mod 启用组合及数值型持久状态；恢复时先部署组合，再精确回写 `d3dx_user.ini`，不修改 Mod INI 默认值。支持同一 Mod 的多个状态槽位。
- 恢复前预览并确认游戏/加载器已退出，备份部署及参数文件，拒绝 namespace 冲突、重复部署名和并发修改。
- 修复 Alt+Tab 触发 Mod 选择/部署路径；游戏快捷键仅作为说明。
- 独立 Beta 分支、安装目录及预发布包，不接入软件自动更新、不替换稳定版。
- Save enabled-mod combinations with numeric persistent state. Restore deployment first, then matching `d3dx_user.ini` values, without rewriting Mod INI defaults. Multiple slots per mod are supported.
- Preview changes, require the user to confirm the game/loader are closed, back up before writing, and reject namespace/name collisions or concurrent edits.
- Prevent Alt+Tab from entering the mod selection/deployment shortcut path. Game shortcuts remain notes.
- Independent beta branch and prerelease package; application updates are disabled and the stable release is unchanged.

详见 / See [v4.0-beta](./v4.0-beta.md)。当前实际游戏恢复成功来自用户测试确认，仍需扩展兼容性测试。 / Real-game restoration was confirmed by the user in their setup; broader compatibility remains to be tested.

## 自 3.9.5 后补充，现并入 4.0.0 / Post-3.9.5 Fix Included in 4.0.0

- 更新器源码现在按主程序 ZIP 文件名精确选择对应的 `.sha256` 附件，仅在没有专属文件时回退到 `SHA256SUMS.txt`；不会误选独立开发者工具的校验文件。此源码修正尚未进入 v3.9.5 二进制包。
- The updater source now pairs the main ZIP with its exact `.sha256` sidecar, falling back to `SHA256SUMS.txt` only when needed. It will not select the standalone Developer Tools sidecar. This source fix is not included in the v3.9.5 binary package.

## v3.9.5 - Bandizip 备用解压与工作区细节 / Bandizip Fallback and Workspace Refinements

### 中文

- 感谢 [CaramelizedCUDA](https://github.com/CaramelizedCUDA) 通过 [PR #4](https://github.com/uyujkk/Integrated_Mod_Manager/pull/4) 贡献 Bandizip 备用解压：无可用 7-Zip 时自动发现 `bz.exe`，支持在线下载和本地压缩包导入；原有 7-Zip 优先级及 ZIP/TAR 处理路径保留。
- Bandizip 路径增加锁定的临时快照、Windows tar 路径/链接检查及有限的 RAR5 头部校验。无法安全检查的归档会停止；不会在 7-Zip 校验或解压失败后改用 Bandizip 重试。
- tar/bz 每次调用最多等待 10 分钟，超时后尝试终止进程树；这一上限也适用于原有 TAR 导入，7-Zip 执行不变。
- 在线列表及详情页识别当前仓库已安装的 Mod，保留重新下载和手动选文件；已追踪列表可在卡片内滚动，安装安全移到右栏，托盘恢复时尝试置前窗口。
- 主程序、兼容入口、更新代理与独立开发者工具统一为 `v3.9.5` / `3.9.5.0`；开发者工具仍单独打包，不进入主程序更新载荷。

### English

- Thanks to [CaramelizedCUDA](https://github.com/CaramelizedCUDA) for the Bandizip fallback in [PR #4](https://github.com/uyujkk/Integrated_Mod_Manager/pull/4). When 7-Zip is unavailable, the app discovers `bz.exe` for online downloads and local archive imports; existing 7-Zip priority and ZIP/TAR paths remain.
- The Bandizip path adds a locked temporary snapshot, Windows tar path/link inspection, and bounded RAR5 header validation. Archives that cannot be inspected safely stop; failed 7-Zip validation or extraction is never retried with Bandizip.
- Each tar/bz invocation has a 10-minute limit and attempts process-tree termination on timeout. This limit also applies to the existing TAR import path; 7-Zip execution is unchanged.
- Online lists and details identify Mods installed in the current repository while retaining re-download and manual file selection. Tracked Mods scroll inside their panel, Install Safety moves to the right column, and tray restoration attempts to foreground the window.
- The main app, compatibility launcher, update agent, and standalone Developer Tools are unified at `v3.9.5` / `3.9.5.0`. Developer Tools remains a separate package outside the main updater payload.

## v3.9.4 - 在线安装与更新工作区完善 / Online Installation and Update Workspace

### 中文

- 宽屏“已追踪 Mod”列表改为响应式双列卡片，窄窗口自动回到单列；配置方案的新建、更新、应用和删除操作统一到紧凑工具行，降低页面高度并改善左右栏对齐。
- GameBanana 条目包含多个文件时，默认选择最新的可用压缩包；详情页保留手动文件选择入口，并显示文件版本、日期、大小与归档状态。
- 在线安装使用分类 ID、中英文角色名、Wiki 名称和别名匹配仓库角色目录；明确匹配会自动推荐，歧义或低置信度结果不会自动猜测。
- 自动下载的本地预览图改为检查最多五张详情截图的真实像素尺寸，优先选择清晰、比例正常的图片；列表缩略图仅作回退，预览失败不阻断安装。
- 继续优化在线卡片、设置页和更新页的信息层级与宽屏利用率；设置页补充开源依赖、项目仓库和作者 B 站主页入口。
- 新增独立的 WinUI 3 图形化开发者工具，可检查版本、仓库路径、目录联接、配置、日志、缓存、备份并导出脱敏诊断；不访问游戏内存、不注入游戏，也不进入主程序自动更新包。
- 主程序、兼容启动器和更新代理统一提升到 `v3.9.4` / `3.9.4.0`；独立开发者工具作为单独的 v3.9.4 下载资产发布。

### English

- Tracked Mods now use a responsive two-column card layout on wide screens and return to one column in narrow windows. Profile create, update, apply, and delete actions share a compact toolbar for better column alignment and lower page height.
- GameBanana items with multiple files default to the newest usable archive. The details pane retains manual selection and shows version, date, size, and archive state.
- Online installation matches repository character folders through category IDs, localized names, Wiki names, and aliases. Confident matches are recommended automatically, while ambiguous or low-confidence matches are never guessed.
- Local previews inspect the decoded dimensions of up to five detail screenshots and prefer a clear image with a usable aspect ratio. The list thumbnail is only a fallback, and preview failure never blocks installation.
- Online cards, Settings, and Updates continue to receive clearer information hierarchy and better wide-screen use. Settings now includes open-source dependency, project repository, and author Bilibili links.
- Added a standalone WinUI 3 graphical Developer Tools app for checking versions, repository paths, directory junctions, configuration, logs, caches, backups, and sanitized diagnostics. It does not access game memory, inject into games, or enter the main updater package.
- The main app, compatibility launcher, and update agent are unified at `v3.9.4` / `3.9.4.0`; standalone Developer Tools is published as a separate v3.9.4 asset.

## v3.9.3 - 高清预览图自动选择 / Clear Preview Image Selection

> 本节记录仅在本地生成、尚未推送或发布到 GitHub 的更新包。
>
> This section describes a locally generated update package that has not been pushed or published to GitHub.

### 中文

- 在线安装不再直接保存低清列表缩略图，而是检查最多五张详情截图与缩略图回退项的真实像素尺寸。
- 优先选择清晰度较高、比例正常的详情图片；过滤解码失败、过小或特别狭长的候选图。
- 复用已经加载到在线图片缓存中的文件，减少重复下载；预览图处理失败不会中断 Mod 下载、解压或追踪记录。
- 保留 v3.9.2 的最新压缩包选择、手动文件选择和角色目录自动路由功能。
- 主程序、兼容启动器和更新代理统一提升到 `v3.9.3` / `3.9.3.0`；独立开发者工具不进入本包。

### English

- Online installation no longer saves the low-resolution list thumbnail directly. It inspects the decoded dimensions of up to five detail screenshots plus the thumbnail fallback.
- Clear detail images with usable aspect ratios are preferred, while undecodable, undersized, and extremely narrow candidates are filtered out.
- Files already present in the online image cache are reused to reduce duplicate downloads. Preview processing failures never interrupt Mod download, extraction, or tracking.
- The newest-archive default, manual file selection, and automatic character-folder routing from v3.9.2 remain included.
- The main app, compatibility launcher, and update agent are unified at `v3.9.3` / `3.9.3.0`; standalone Developer Tools remains outside this package.

## v3.9.2 - 在线文件选择与角色目录路由 / Online File Selection and Character Folder Routing

> 本节记录仅在本地生成、尚未推送或发布到 GitHub 的更新包。
>
> This section describes a locally generated update package that has not been pushed or published to GitHub.

### 中文

- GameBanana 条目包含多个文件时，默认下载最新的可用压缩包；排序不再依赖接口原始返回顺序。
- 在线详情页新增并保留手动文件选择入口，显示文件名、版本、日期、大小和归档状态。
- 在线安装的本地预览图改为从详情截图中选择：程序读取候选图实际像素尺寸，优先保存清晰、比例正常的图片，只有详情图不可用时才回退到列表缩略图。
- 修复下载流程丢失角色上下文的问题；下载前会结合分类 ID、中英文角色名、Wiki 信息与别名匹配仓库一级角色目录。
- 明确匹配时自动预选角色文件夹并显示“推荐”；歧义或低置信度结果不会自动选择，继续提供仓库根目录和系统文件夹选择器。
- 修复刷新下载信息时已识别角色名称被通用分类覆盖的问题，并补充本地常用角色目录别名。
- 主程序、兼容启动器和更新代理统一提升到 `v3.9.2` / `3.9.2.0`；独立开发者工具不进入本包，继续保持独立 v3.9.1 包。

### English

- GameBanana items with multiple files now default to the newest usable archive without depending on the API's original order.
- The online details pane retains manual file selection with file name, version, date, size, and archive-state metadata.
- Local previews created during online installation are now selected from detail screenshots by decoded pixel dimensions, preferring a clear image with a usable aspect ratio and falling back to the list thumbnail only when necessary.
- Fixed loss of character context during download. Category IDs, localized character names, Wiki metadata, and aliases now match first-level character folders before extraction.
- A confident match is preselected and labeled Recommended. Ambiguous or low-confidence results are not guessed; repository-root and system folder-picker fallbacks remain available.
- Preserved previously inferred character identity when download metadata refresh returns a generic category, and added a locally used folder-name alias.
- The main app, compatibility launcher, and update agent are unified at `v3.9.2` / `3.9.2.0`. Standalone Developer Tools remains outside this package at v3.9.1.

## v3.9.1 - 工作区细化与独立开发工具 / Workspace Refinement and Standalone Developer Tools

> 本节记录尚未推送或发布到 GitHub 的本地候选版本。
>
> This section describes a local release candidate that has not been pushed or published to GitHub.

### 中文

- 重新整理“更新”页面，将已追踪 Mod、下载任务、配置方案、安装安全和安装备份按使用频率组织，压缩卡片高度并减少宽屏留空。
- 优化在线 Mod 卡片的角色名称、热度和统计信息样式，使用克制的小圆角矩形、边缘标线和更清晰的层级，不再使用圆形内容框。
- 在设置页加入所调用开源程序、项目地址和作者 B 站主页；采用固定视口的双列布局，避免设置页整体上下滚动。
- 新增独立 WinUI 3 图形化开发者工具 `IntegratedModManager.DeveloperTools.exe`，可检查主程序版本、仓库路径、目录联接、配置、日志和存储占用。
- 开发者工具支持文件搜索、JSON 校验、配置快照和脱敏诊断导出；不会执行任意命令、访问游戏内存、注入游戏或自动上传数据。
- 主程序与开发者工具使用独立发布包和 SHA-256。开发者工具不编译进主程序，也不写入主程序的自动更新托管文件清单。
- 主程序、启动器、更新代理和独立开发者工具统一使用 `v3.9.1` / `3.9.1.0` 版本标识。

### English

- Reorganized the Updates page around tracked Mods, download tasks, profiles, installation safety, and backups, reducing card height and unused wide-screen space.
- Refined online Mod card character, heat, and statistic labels with restrained small-radius rectangles, edge markers, and clearer hierarchy instead of circular content frames.
- Added open-source dependency, project repository, and author Bilibili links to Settings, using a fixed-viewport two-column layout without whole-page vertical scrolling.
- Added the standalone WinUI 3 `IntegratedModManager.DeveloperTools.exe` utility for inspecting app versions, repository paths, junctions, configuration, logs, and storage usage.
- Developer Tools supports file search, JSON validation, configuration snapshots, and sanitized diagnostic export. It does not execute arbitrary commands, access game memory, inject into games, or upload data automatically.
- The main application and Developer Tools use separate release archives and SHA-256 files. Developer Tools is not compiled into the main app or included in its managed updater payload.
- Unified the main app, launcher, update agent, and standalone Developer Tools at `v3.9.1` / `3.9.1.0`.

## v3.9.0 - 现代化工作台 / Modern Workspace

### 中文

- 完整重构仪表板、仓库工作台、在线浏览、更新与设置页面，宽屏、半屏和紧凑窗口使用独立响应式排版；仪表板主模块在宽屏下共享顶线与底线。
- 将仓库路径与启动器设置整合到仪表板，每个仓库独立保存并直接显示配置、GameBanana 分类、目标游戏和 Wiki 映射。
- 新增最小化到系统托盘选项；托盘提示、通知和菜单显示当前仓库、Mod 数量、路径就绪状态、在线来源和应用版本。
- 新增 Mod 快捷键只读自动识别：扫描 `.ini` 的 `[Key...]` 段，整理按键组合和目标变量，并按当前中文/English 界面生成更可读的功能说明。
- 快捷键编辑器改为动态行，不再限制 10 行；保留 256 条扫描防御上限以避免异常配置耗尽界面资源。
- 补全《明日方舟：终末地》的 GameBanana 分类、Wiki 入口和在线干员目录更新，并保留原神、绝区零与崩坏：星穹铁道预设。
- 修复导入 Mod 的文件选择器异常会终止程序的问题；修复下载中心进度回退、阶段覆盖和任务卡反复重建造成的跳动。
- 应用图标改为透明背景、多分辨率 Windows 11 Fluent 风格，并显式应用到原生标题栏和发布入口。
- 正式入口更名为 `IntegratedModManager.exe`。v3.9.0 发布包保留一代 `ModFolderCopier.exe` 兼容入口，使 v3.8.5 的旧更新代理能够验证、安装并重新启动新版本。
- 版本统一提升到 `v3.9.0` / `3.9.0.0`；发布流程验证三组测试、覆盖率阈值、WinUI x64 构建、精简发布包、SHA-256 和更新代理事务。

### English

- Rebuilt the Dashboard, repository workspace, online browser, update, and settings pages with dedicated responsive layouts for wide, split, and compact windows. Primary Dashboard modules share top and bottom alignment on wide screens.
- Integrated path and launcher settings into the Dashboard. Every repository stores and displays independent paths, GameBanana category, target game, and Wiki mapping.
- Added optional minimize-to-system-tray behavior. The tray tooltip, notification, and menu expose the active repository, Mod count, path readiness, online source, and app version.
- Added read-only Mod shortcut discovery from `.ini` `[Key...]` sections. Key combinations and target variables are normalized into readable descriptions in the active Chinese or English UI language.
- Replaced the fixed ten-row shortcut editor with dynamic rows, retaining only a 256-entry defensive scan ceiling for malformed input.
- Added Arknights: Endfield GameBanana category, Wiki entry, and refreshable online operator catalog while retaining Genshin Impact, Zenless Zone Zero, and Honkai: Star Rail presets.
- Prevented file-picker exceptions during Mod import from terminating the process, and fixed progress regression, phase overwrite, and task-card reconstruction that made downloads jump.
- Replaced the application icon with a transparent, multi-resolution Windows 11 Fluent-style asset applied to both the native title bar and release entry points.
- Renamed the official entry point to `IntegratedModManager.exe`. The v3.9.0 package retains one generation of `ModFolderCopier.exe` compatibility so the v3.8.5 updater can validate, install, and restart the new release.
- Unified the release at `v3.9.0` / `3.9.0.0`; release verification covers all test suites, coverage gates, the WinUI x64 build, minimal package contents, SHA-256 output, and update-agent transactions.

## v3.8.5 - 选择稳定性与下载进度修复 / Selection Stability and Download Progress Fix

### 中文

- Mod 预览图改为完整等待并捕获错误的文件流加载；快速切换选择时，已过期的图片加载结果不会再覆盖当前选择。
- 选择 Mod 时的目录、图片、快捷键和链接信息读取加入统一异常边界；双击部署前的同角色链接扫描及冲突扫描也不会再让异常逃逸并终止程序。
- 下载中心不再周期性销毁并重建整组任务卡和进度条，下载过程中只原位更新当前任务控件。
- 下载网络分块的界面通知限制为最多每 125 毫秒一次，避免大量过期回调堵塞界面线程。
- 下载阶段和百分比现在只能向前推进；旧的“下载中”回调不能覆盖“解压中”“正在取消”或完成状态。
- 无法获知文件总大小时改用不确定进度动画；页面顶部进度只接受当前前台下载任务的更新。
- 整理 v3.8.1/v3.8.2 跨 Mod 内部状态实验，明确整文件热覆盖、变量桥接和 EFMI 常驻控制器暂时无法可靠通用于任意第三方 Mod，因此不包含在发布包中。
- 新增试验结论文档，明确目录联接只能保留 Mod 文件夹内部的落盘写入，不等同于恢复 EFMI 根目录或游戏内存中的 `$变量`。

### English

- Mod preview images now load through an awaited file stream with complete error handling; stale image results can no longer replace the current selection during rapid switching.
- Mod selection has a unified exception boundary around directory, image, shortcut, and link reads. Same-character link inspection and conflict scanning before deployment can no longer terminate the app through an escaped event-handler exception.
- The download center now updates persistent task controls in place instead of periodically destroying and rebuilding every task card and progress bar.
- Network-chunk UI notifications are throttled to at most one every 125 milliseconds, preventing stale callbacks from flooding the UI thread.
- Download phases and percentages are monotonic. Older downloading callbacks cannot overwrite extracting, canceling, or terminal states.
- Downloads with an unknown total size use an indeterminate animation, and the page header only accepts updates from the current foreground task.
- Organized the v3.8.1/v3.8.2 cross-mod state experiments. Whole-file hot replacement, variable bridges, and the EFMI resident controller are not reliable for arbitrary third-party mods and are therefore not shipped.
- Added a conclusions document clarifying that directory junctions preserve writes inside mod folders only; they do not restore root-level EFMI or in-memory `$variables`.

## v3.8.4 - 链接切换与 RAR 修复 / Link Switching and RAR Fix

### 中文

- 修复新版 7-Zip 的 RAR 技术清单包含空 `Symbolic Link`、`Hard Link` 字段时，被误判为压缩包含链接的问题；字段有真实目标时仍会拒绝解压。
- 链接模式下，部署同一第一层角色目录里的另一个 Mod，会在同一可回滚事务中自动断开该角色的旧目录联接，再创建新联接。
- 自动断链只处理目标确实指向同角色仓库 Mod 的目录联接，不删除普通复制目录，也不处理其他角色的链接。
- 冲突扫描会忽略即将被自动断开的旧链接；失败时恢复切换前的旧链接。
- 收紧路径区域排版，将链接模式开关与说明放进同一横向信息栏；在线解压错误现在显示压缩包文件名和具体原因。

### English

- Fixed false link detection when modern 7-Zip RAR listings include empty `Symbolic Link` and `Hard Link` properties; populated link targets remain blocked.
- In link mode, deploying another mod under the same first-level character folder now disconnects the previous character junction and creates the new one in the same rollback-capable transaction.
- Automatic disconnection only removes junctions that resolve to sibling Mods in the same character repository folder. Normal copied folders and other characters are left unchanged.
- Conflict detection ignores links that are about to be replaced, and a failed switch restores the previous link.
- Compacted the path section by placing the link toggle and explanation in one horizontal information bar; online extraction errors now include the archive name and the actual reason.

## v3.8.3 - 目录联接部署实验 / Directory Junction Deployment Lab

### 中文

- 在未修改的 v3.8.0 基线上加入每仓库独立的“目录联接部署”开关，原复制模式继续保留。
- 单个 Mod 和配置方案均可在目标 Mods 文件夹创建 Windows 目录联接，加载器与仓库使用同一份实际文件。
- 链接状态单独显示为“已链接”；移除操作只删除 reparse point，不递归删除仓库目标。
- 安装备份和撤销清单可以记录并恢复目录联接目标，不再尝试把链接目标完整复制进备份。
- 新增真实文件系统测试，覆盖链接写入回仓库、安全移除、事务移动和路径循环保护。
- 此模式只同步 Mod 文件夹内部写入；XXMI 的 `d3dx_user.ini` 位于 EFMI 根目录，不在目录联接范围内。

### English

- Added a per-repository directory-junction deployment option on the untouched v3.8.0 baseline while retaining copy deployment.
- Individual mods and configuration profiles can create Windows directory junctions so the loader and repository use the same physical files.
- Linked mods have a distinct UI state. Removal deletes only the reparse point and never recursively deletes the repository target.
- Install transactions record and restore junction targets instead of copying the linked target into backup storage.
- Added real filesystem tests for write-through behavior, safe removal, transactional moves, and path-cycle rejection.
- This mode shares writes inside the mod folder only; XXMI's root-level `d3dx_user.ini` is outside the junction.

## v3.8.1—v3.8.2 跨 Mod 状态实验（未发布） / Cross-Mod State Experiments (Not Released)

### 中文

- v3.8.1 Hot Injection Lab 尝试完整快照并热替换 `d3dx_user.ini`；共享文件覆盖范围过大，且 F10 重载可能先把旧内存值写回文件。
- v3.8.1 Persistent State Lab 尝试只合并 `global persist` 标量，并分别实现离线恢复与临时桥接双 F10；它无法覆盖纯内存、复杂类型、后续命令重写和不同加载器分支时序。
- v3.8.2 EFMI Resident Lab 尝试生成常驻受控 Mod 副本及方案控制器；只适用于能够证明完整门控的标准结构，未完成任意第三方 Mod 兼容性、性能和真实游戏验证。
- 三种原型均未进入正式发布。通用的跨 Mod `$变量` 自动保存与恢复目前标记为**暂时无法实现**；完整结论见 [试验路线与当前结论](../research/跨Mod状态保存试验结论.md)。

### English

- v3.8.1 Hot Injection Lab snapshotted and hot-replaced the entire `d3dx_user.ini`; the shared-file scope was too broad, and F10 reload could write stale in-memory values over the replacement.
- v3.8.1 Persistent State Lab merged scalar `global persist` values through offline restore or a temporary two-F10 bridge; it could not cover in-memory-only state, complex types, later command overrides, or loader-specific sequencing.
- v3.8.2 EFMI Resident Lab generated resident controlled mod copies and a profile controller; it only supported structures with provable complete gating and lacked arbitrary third-party compatibility, performance, and real-game validation.
- None of these prototypes entered a release. Universal automatic persistence and restoration of cross-mod `$variables` is currently marked **temporarily infeasible**; see [Experiment Routes and Current Conclusions](../research/跨Mod状态保存试验结论.md).

## v3.8.0 - 重要更新 / Major Update

### 中文

- 完成文件系统、压缩包导入、在线资源下载、本地更新和持久化链路的安全审查与修复。
- ZIP 解压会拒绝目录穿越和符号链接；7-Zip 与 TAR 在正式解压前验证全部条目，并拒绝符号链接、硬链接和目标目录外路径。
- 文件夹复制、删除和更新替换会检查重解析点与目标边界，避免操作越过用户选择的仓库、目标文件夹或安装目录。
- 在线预览图下载新增取消、超时、内容类型和文件大小限制，并使用临时文件完成后再替换正式预览图。
- 自动更新新增严格包结构校验、SHA-256 文件名绑定校验、托管文件清单、旧文件清理和新版本启动失败自动回滚。
- SQLite 写入、配置恢复、备份清理和关键异常增加日志与失败保护，减少静默错误。
- 修复自动更新下载完成后临时文件流未及时释放，导致更新代理无法读取 `.zip.download` 文件的问题。
- 更新代理会额外拒绝 ZIP 中的符号链接和重解析点条目，避免更新包绕过安装目录边界。
- 抽取可复用的核心代码库，将自动化测试扩展至 45 项，覆盖路径边界、校验文件解析、下载文件关闭与哈希计算，以及更新事务、回滚和安全解压。
- 新增统一的本地验证脚本与 GitHub Actions 持续集成：每次推送和拉取请求都会运行两套测试、收集覆盖率，并构建 WinUI x64 应用、启动器和更新代理。
- 应用、启动器和本地更新组件统一提升至 `v3.8.0`，发布包继续只包含应用及必要运行文件。

### English

- Completed a security-focused review of filesystem operations, archive import, online downloads, local updates, and persistence paths.
- ZIP extraction rejects traversal and symbolic links; 7-Zip and TAR entries are validated before extraction and symbolic links, hard links, or paths outside the destination are blocked.
- Folder copy, deletion, and update replacement now validate reparse points and destination boundaries so operations cannot escape the selected repository, target folder, or install directory.
- Online preview downloads now enforce cancellation, timeouts, content types, and size limits, with atomic replacement from a temporary file.
- Automatic updates now enforce package layout, bind SHA-256 entries to the expected package filename, maintain a managed-file manifest, remove obsolete managed files, and roll back when the new runtime cannot start.
- SQLite writes, configuration recovery, backup cleanup, and critical exception paths have stronger logging and failure protection.
- Fixed the update download stream not being released before the updater opened the `.zip.download` file.
- The update agent now also rejects symbolic-link and reparse-point entries in ZIP packages so an update cannot escape the installation boundary.
- Expanded the reusable core libraries to 45 automated tests covering path boundaries, checksum parsing, download-file disposal and hashing, update transactions, rollback, and safe extraction.
- Added one shared local verification script and GitHub Actions workflow that run both test suites, collect coverage, and build the WinUI x64 app, launcher, and update agent on every push and pull request.
- Unified the app, launcher, and local updater at `v3.8.0`; release archives continue to contain only the application and required runtime files.

## v3.6.1

### 中文

- 优化在线角色收藏按钮，为按钮预留独立空间并使用主题色显示收藏状态，避免遮挡长角色名。
- 调整角色卡片与垂直滚动滑块的间距，修复滑块紧贴或覆盖卡片的问题。
- 修复终末地在线 Mod 下载量不显示的问题，统一复用其他预设仓库的 GameBanana 下载量回填、SQLite 缓存与热度重算流程。
- 重写纯文字中英文手册：GitHub 提供完整功能手册，发布包内提供精简快速使用手册。

### English

- Refined online character favorite buttons with reserved space and theme-aware favorite states so long character names remain readable.
- Corrected spacing between character cards and the vertical scroll thumb.
- Fixed missing Endfield download counts by using the same GameBanana enrichment, SQLite cache, and heat-score recalculation path as the other presets.
- Rewrote the text-only Chinese and English manuals: GitHub hosts the complete guides, while the release package includes concise quick-start guides.

## v3.6.0

### 中文

- 新增可关闭的启动更新检查；发现新版本后询问用户，并自动下载 Release ZIP、显示进度、校验、安装和重启。
- 更新代理继续保留仓库、路径、界面配置和 SQLite 数据；更新失败仍会回滚旧版本。
- 在线角色新增按仓库收藏和置顶功能。
- 安装备份新增完整列表，显示创建时间、涉及 Mod 和占用空间，任意备份均可手动恢复。
- 固定保留 10 份改为用户可设置 0.5 至 100 GB 的磁盘容量上限，并按时间自动清理旧备份。
- 引入 SQLite 持久化在线分页、角色目录、详情、下载量、版本、收藏与本地文件索引，提高扫描、筛选、搜索和查重速度。
- 新增脱敏诊断报告导出与 GitHub 问题提交入口，不收集用户本地路径和访问凭据。
- 新增 Alt+1~5、Ctrl+F、Ctrl+U、F5、Esc 快捷操作，并改进 Tab、焦点、屏幕阅读器、缩放、高对比度与动画偏好适配。

### English

- Added optional startup update checks with confirmation, Release ZIP download progress, verification, installation, and automatic restart.
- The updater preserves repositories, paths, interface settings, and SQLite data, while retaining rollback on failed startup.
- Added per-repository online character favorites pinned to the top.
- Added a complete backup list with creation time, affected mods, storage usage, and manual restore for any entry.
- Replaced the fixed ten-backup policy with a configurable 0.5-100 GB storage cap and time-based pruning.
- Added SQLite persistence for online pages, character catalogs, details, download metrics, version data, favorites, and the local file index.
- Added sanitized diagnostic export and a user-reviewed GitHub issue workflow without collecting private paths or credentials.
- Added Alt+1-5, Ctrl+F, Ctrl+U, F5, and Escape shortcuts plus better Tab, focus, screen-reader, scaling, high-contrast, and animation-preference support.

## v3.5.1

### 中文

- 修复打开在线 Mod 详情后，列表工作区被错误压缩并居中、左侧出现大面积空白的问题。
- 移除在线工作区和结果区的固定宽度反馈计算，改为直接使用 SplitView 分配的实际可用宽度。
- 详情面板展开或关闭后重新计算角色栏方向和方块卡片列数。

### English

- Fixed the online mod workspace being narrowed and centered with a large blank area after opening details.
- Removed the fixed-width feedback calculation and now uses the actual width allocated by SplitView.
- Recalculates the character rail orientation and grid columns whenever the details pane opens or closes.

## v3.5.0

### 中文

- 新增按仓库保存、更新、应用和删除的配置方案，可快速切换一整套已启用 Mod。
- 应用配置方案时只管理当前仓库中能够识别的 Mod，目标文件夹里的未知目录保持不变。
- 新增安装前冲突检测，按相对文件路径检查当前 Mod 与目标文件夹中其他 Mod 的重复文件。
- 复制、移除及应用配置方案前会建立事务备份；操作失败时自动恢复，也可手动撤销最近一次成功变更。
- 新增下载任务中心，集中显示下载与解压进度、任务状态，并支持取消任务、打开目录和清理已完成记录。
- 安装事务备份自动轮换，仅保留最近 10 份，避免长期占用磁盘空间。

### English

- Added per-repository configuration profiles that can be saved, updated, applied, and deleted to switch complete mod setups.
- Applying a profile only manages mods recognized in the active repository; unknown folders in the target directory remain untouched.
- Added pre-install conflict detection based on duplicate relative file paths across installed mods.
- Copy, remove, and profile operations now create transaction backups, automatically restore on failure, and support manually undoing the latest successful change.
- Added a download task center with download and extraction progress, cancellation, open-folder actions, and finished-task cleanup.
- Installation transaction backups rotate automatically and retain only the latest 10 entries.

## v3.4.2

### 中文

- 在线列表支持取消过期请求，切换仓库、角色或重复刷新时不再保留旧请求。
- GameBanana 返回 `429` 后启用指数冷却并遵循服务器重试时间，避免连续请求加重限流。
- 新增实时数据、缓存时间、离线缓存、冷却倒计时和超时停止状态提示。
- 在线列表与方块模式改用 WinUI 虚拟化容器，只为可见项目创建卡片，降低长列表内存与图片请求压力。
- 配置文件改为原子写入，最近备份自动轮换；主配置损坏时会恢复最近有效备份。
- 本地更新会在安装目录保留最近三个版本备份；新版本启动失败时自动回滚并重新启动旧版本。
- 在线列表超时后暂停同一配置的自动重试，避免 5 秒超时通知和加载流程无限循环。
- 修复角色筛选动画重置布局坐标，导致 Mod 卡片覆盖搜索、排序和翻页控件的问题。
- 修复在线工作区宽度与右侧内边距计算，统一上一页/下一页按钮尺寸，并移除被裁切的重复提示。

### English

- Online list requests can now be cancelled, so repository, character, and refresh changes do not leave obsolete requests running.
- `429` responses trigger exponential cooldown while respecting server retry guidance.
- Added visible live-data, cache-age, stale-cache, cooldown, and timeout status indicators.
- List and grid modes now use WinUI virtualized containers, creating cards only for visible items.
- Configuration files use atomic writes and rotating backups, with automatic recovery from the latest valid copy.
- Local updates retain the latest three version backups and automatically restore the previous version if the new runtime cannot start.
- Automatic retries for the same online configuration now pause after a timeout, preventing repeated five-second timeout notifications and reload loops.
- Fixed character-filter animations resetting layout coordinates and moving mod cards over the search, sort, and pagination controls.
- Corrected online workspace width and right-padding calculations, made both pagination buttons consistent, and removed their clipped duplicate tooltips.

## v3.4.1

### 中文

- 角色列表优先显示本地目录缓存，缓存超过 30 天时继续显示旧数据并在后台更新。
- 角色头像优先使用磁盘缓存，未缓存头像限制为最多 3 个并发下载。
- 切换仓库、语言或重建角色栏时取消旧头像任务，避免错位与无效请求。
- 图片请求遇到 `429` 或临时服务器错误时自动退避重试。
- 手动刷新在线 Mod 时同步触发后台角色目录更新，但不阻塞 Mod 列表加载。

- 在线 Mod 列表请求超过 5 秒会自动停止；优先显示本地缓存，没有缓存时保留当前内容并关闭加载遮罩。
- 修复方块模式在窗口或详情面板宽度变化后沿用旧宽度、导致卡片偏左和右侧留白的问题。

### English

- Character lists now show the local catalog cache first and keep stale data visible while refreshing it in the background after 30 days.
- Character avatars use the disk cache first, with at most three uncached avatar downloads running concurrently.
- Obsolete avatar tasks are cancelled when switching repositories, changing language, or rebuilding the character rail.
- Image requests retry with backoff after `429` responses or temporary server errors.
- Manually refreshing online mods also refreshes the character catalog in the background without blocking the mod list.
- Online mod list requests now stop automatically after five seconds; local cache is preferred, otherwise current content is preserved and the loading overlay closes.
- Fixed grid view retaining a stale width after window or details-pane changes, which could shift cards left and leave unused space on the right.

## v3.4.0

### 中文

- 修复原神、崩坏：星穹铁道和绝区零角色分类可读取数量但不显示 Mod 的匹配问题。
- 三款游戏改用官方外服英文角色名辅助匹配，同时保留中文 Wiki 头像、中文名和角色链接。
- 恢复稳定的在线 Mod 列表读取方式，角色目录按月独立更新，避免与 Mod 请求互相阻塞。
- 修复三款游戏下载量偶发长期缺失的问题，缺失数据改为低频顺序补全并缓存 12 小时。
- 仓库总览卡片支持双击切换当前仓库。
- 发布 ZIP 改为仅包含应用与必要运行文件，不再附带 README 和使用文档。

### English

- Fixed character filters that returned category counts but displayed no mods for Genshin Impact, Honkai: Star Rail, and Zenless Zone Zero.
- Added official global English character names for matching while preserving Chinese Wiki avatars, names, and character links.
- Restored the stable online mod list loading path and kept the monthly character catalog refresh independent from mod requests.
- Fixed intermittently missing download counts by filling absent values sequentially at a low request rate and caching them for 12 hours.
- Added double-click repository switching on dashboard cards.
- Release ZIPs now contain only the application and required runtime files, without README or user-guide documents.

## v3.3.2

### 中文

- 修复原神、崩坏：星穹铁道和绝区零在线 Mod 下载量长期显示为 0 的问题。
- 缺失的下载量改为低频顺序补全，并使用 12 小时本地缓存，避免高并发和重复请求。
- 仓库总览卡片支持双击切换当前仓库，卡片内按钮不会误触发切换。

### English

- Fixed download counts remaining at zero for online Genshin Impact, Honkai: Star Rail, and Zenless Zone Zero mods.
- Missing counts are now filled sequentially at a low request rate and cached locally for 12 hours.
- Repository dashboard cards can now be double-clicked to switch the active repository without interfering with card buttons.

## v3.3.1

### 中文

- 原神、崩坏：星穹铁道和绝区零改为读取 HoYoWiki 官方外服英文角色名。
- 通过官方页面 ID 配对中英文角色，提升 GameBanana 角色分类匹配准确度。
- 修复选择中文角色后，已读取的英文分类 Mod 被界面二次过滤隐藏的问题。
- 保留中文 Wiki 的头像、中文名和链接，未配对角色继续使用原翻译回退。
- 角色目录仍按月独立缓存，不增加 GameBanana 列表请求并发。

### English

- Added official HoYoWiki English character names for Genshin Impact, Honkai: Star Rail, and Zenless Zone Zero.
- Paired Chinese and English names by official entry page ID for more accurate GameBanana category matching.
- Fixed loaded mods being hidden by a second exact-name filter when a Chinese character was selected.
- Preserved Chinese Wiki avatars, names, and links, with the existing translation fallback for unmatched entries.
- Kept the character catalog on its independent monthly cache without increasing GameBanana list concurrency.

## v3.3.0

### 中文

- 在线 Mod 页面重构为角色、Mod 列表与详情预览三栏布局，并可在中小窗口自动调整。
- 接入终末地 Wiki 角色头像与中英文名称，角色筛选直接读取对应 GameBanana 分类。
- 角色筛选后每页完整显示在线结果，修复分类数组越界、漏项和数据读取不完整问题。
- 优化 Mod 卡片、独立详情面板、预览区域与操作按钮，修复滚动条遮挡内容的问题。
- 应用显示版本、主程序、启动器和本地更新组件统一提升至 `v3.3.0`。

### English

- Reworked Online Mods into character, mod-list, and detail-preview columns with responsive behavior on smaller windows.
- Added Endfield Wiki character avatars and bilingual names mapped to the corresponding GameBanana categories.
- Character filters now show complete page results and avoid category index, missing-item, and incomplete-data errors.
- Improved mod cards, the independent details panel, image previews, and action buttons, and fixed scrollbars covering content.
- Advanced the displayed version, main app, launcher, and local update agent to `v3.3.0`.

## v3.2.1

### 中文

- 重构在线 Mod 浏览布局，宽屏使用角色、Mod 列表和详情三栏，中小窗口自动调整角色栏方向。
- 接入终末地 Wiki 角色头像与中英文名称，并将角色映射到对应 GameBanana 分类。
- 角色筛选后每页完整显示在线结果，修复部分分类的数组越界、漏项和读取不完整问题。
- 优化 Mod 卡片、详情预览和操作按钮排版，修复滚动条覆盖角色或 Mod 内容的问题。

### English

- Reworked online browsing into character, mod-list, and details columns, with a responsive character rail on smaller windows.
- Added Endfield Wiki character avatars and bilingual names mapped to the corresponding GameBanana categories.
- Character filters now show complete page results and avoid category index, missing-item, and incomplete-data errors.
- Improved mod cards, detail previews, and action buttons, and fixed scrollbars covering character or mod content.

## v3.2.0

### 中文

- 设置页改为统一的 Fluent 行式布局，新增舒适/紧凑界面密度与减少动态效果选项。
- 自动记住窗口位置、窗口大小和界面密度，并在启动时将窗口恢复到可用屏幕范围内。
- 在线 Mod 图片加入本地缓存与自动清理机制，提升重复浏览速度并减少网络调用。
- 预览图查看器支持滚轮缩放和拖动查看，文件夹列表新增右键快捷操作。
- 继续统一浅色/深色模式下按钮、列表项、焦点和选中状态的视觉表现。

### English

- Reworked Settings into consistent Fluent rows and added comfortable/compact density plus reduced-motion options.
- Added window size, position, and density persistence with safe on-screen restoration.
- Added a self-trimming local cache for online mod images to improve repeat browsing and reduce network calls.
- Added wheel zoom and panning to the preview viewer plus right-click actions for local folder lists.
- Further unified button, list-item, focus, and selection visuals across light and dark themes.

## v3.1.3

### 中文

- 新增本地 ZIP 更新：把规范命名的新版发布包放入现有程序文件夹，启动后即可自动识别并确认安装。
- 更新在主程序退出后由独立组件完成，并在完成后自动重新启动程序。
- 更新时保留 `config.ini` 与 `beta-shell.json`，仓库、路径、语言、主题、快捷键和 Mod 链接配置不会被发布包覆盖。
- 新增更新包结构和解压路径安全校验；替换失败时会尝试回滚原文件。

### English

- Added local ZIP updates: place a correctly named newer release package in the existing app folder, then launch the app to detect and install it.
- Updates are applied by a separate component after the main app exits, followed by an automatic restart.
- `config.ini` and `beta-shell.json` are preserved, so repositories, paths, language, theme, shortcuts, and mod links are not overwritten.
- Added package-structure and safe-extraction validation, with best-effort rollback if file replacement fails.

## v3.1.2

### 中文

- 修复浅色模式下快捷键输入框在普通或焦点状态错误使用深色主题资源的问题。
- 快捷键输入框的背景、边框和只读文字现在会严格跟随应用当前主题。

### English

- Fixed the shortcut input incorrectly using dark-theme resources in light mode.
- Shortcut backgrounds, borders, and read-only text now consistently follow the active app theme.

## v3.1.1

### 中文

- 修复设置页更新按钮没有显示文字的问题。
- 修复英文模式下在线 Mod 页的刷新、上一页和下一页按钮仍显示中文的问题。
- 修复浅色模式导航按钮错误使用深色主题资源的问题，并统一选中边框颜色。
- 统一按钮文案刷新逻辑，确保切换语言和在线加载结束后保持正确语言。

### English

- Fixed the missing label on the Settings update button.
- Fixed Chinese refresh, previous-page, and next-page labels appearing in the English online-mod interface.
- Fixed navigation buttons incorrectly using dark-theme resources in light mode and standardized selected borders.
- Centralized button-label refresh logic so language changes and completed online loads keep the correct language.

## v3.1.0

### 中文

- 新增按仓库配置在线来源、目标游戏和 GameBanana 皮肤分类 ID。
- 不同仓库现在可以使用不同游戏和分类的在线 Mod 数据。
- 放宽在线分类过滤规则，分类名称中包含 `Skins` 即可显示。
- 同步更新应用显示版本、文件版本、发布包和中英文文档。

### English

- Added per-repository online source, target game, and GameBanana skin category ID settings.
- Different repositories can now use online data from different games and categories.
- Relaxed online category filtering so any category containing `Skins` is accepted.
- Synchronized the app version, file version, release package, and bilingual documentation.

## v3.0.2

### 中文

- 新增 `.rar`、`.zipx`、`.zst`、`.tar.zst` 和 `.cab` 支持。
- 为 `.7z`、`.rar`、`.zipx` 和 `.cab` 接入 7-Zip 解压后端。
- 构建脚本会把可用的 `7z.exe`、`7z.dll` 和许可证复制到发布目录。
- 应用内 GitHub 更新检查和仓库链接切换到 `Integrated_Mod_Manager`。
- 发布包改用当前仓库名称。

### English

- Added support for `.rar`, `.zipx`, `.zst`, `.tar.zst`, and `.cab`.
- Added a 7-Zip extraction backend for `.7z`, `.rar`, `.zipx`, and `.cab`.
- Updated the build script to copy available `7z.exe`, `7z.dll`, and license files into the release output.
- Switched in-app GitHub update checks and repository links to `Integrated_Mod_Manager`.
- Renamed the release package to match the repository.

## v3.0.1

### 中文

- 新增专用应用图标，并应用到 WinUI 主程序和外层启动器。
- 重新整理 GitHub 发布包，使用户可以下载后直接解压运行。
- 修复启动器程序集标题、产品名称和启动失败提示中的乱码。
- 同步更新 README、英文说明、使用说明和更新报告。

### English

- Added a dedicated application icon to both the WinUI app and launcher.
- Reorganized the GitHub release package for direct download and extraction.
- Fixed mojibake in launcher metadata and startup error messages.
- Synchronized the README, English guide, user guide, and update report.

## v3.0

### 中文

- 将单仓库界面升级为多仓库工作区，支持创建、编辑、重命名、删除和切换仓库。
- 新增仪表板、仓库、在线、更新和设置五个主要模块。
- 每个仓库可独立保存 Mod 存储路径、目标路径、启动器和在线配置。
- 在线 Mod 模块接入 GameBanana 分类读取、分页、角色筛选、搜索和多种排序。
- 将在线 Mod 列表和固定详情预览拆分为独立面板，并扩大详情显示区域。
- 支持在线详情图片、说明、页面访问、下载和自动解压。
- 自动识别介绍文本中的付费、订阅、点赞解锁、延时公开等潜在访问要求。
- 尝试从在线介绍中提取快捷键，并按界面语言保存功能描述。
- 在线安装后记录来源链接、远程 ID、预览图和更新时间。
- 新增已安装 Mod 更新模块，支持手动或定期检查、查重和删除追踪记录。
- 新增 GitHub 软件版本检查和 Release 更新说明显示。
- 改进在线缓存与详情加载，减少重复网络请求。
- 优化浅色、深色主题和窗口自适应排版。
- 完成中文界面与文档乱码修复。

### English

- Upgraded the single-repository UI to a multi-repository workspace with create, edit, rename, delete, and switch actions.
- Added five primary areas: Dashboard, Repository, Online, Updates, and Settings.
- Each repository can store separate mod, target, launcher, and online settings.
- Connected Online Mods to GameBanana category loading, paging, character filters, search, and multiple sort modes.
- Split the online list and fixed detail preview into independent panels with a larger detail area.
- Added online images, descriptions, page access, downloading, and automatic extraction.
- Added best-effort detection of payment, subscription, like-unlock, delayed-public-release, and similar access requirements.
- Added best-effort shortcut extraction from online descriptions with language-aware action text.
- Recorded source links, remote IDs, previews, and update timestamps after online installation.
- Added tracked mod updates with manual or scheduled checks, deduplication, and record removal.
- Added GitHub app-version checks and Release note display.
- Improved online caching and detail loading to reduce repeated network requests.
- Refined light/dark themes and responsive window layouts.
- Fixed Chinese UI and documentation encoding issues.

## v2.2.8

### 中文

- 顶部导入操作统一为导入到当前选中的第一层文件夹。
- 保留第二层区域拖放压缩包并自动解压导入。
- 点击输入框外部可清除输入焦点。
- 快捷键输入框只在当前选中时显示高亮。

### English

- Standardized the top import action to target the selected first-level folder.
- Preserved drag-and-drop archive extraction in the second-level area.
- Added click-outside focus clearing for text inputs.
- Limited shortcut highlighting to the currently selected field.

## v2.2.7

### 中文

- 调整信息区与主模块宽度，使整体排版对齐。
- 修复深色模式下快捷键和描述输入框颜色不协调。
- 支持将压缩包拖到第二层区域后自动解压导入。
- 单顶层文件夹会直接导入；散文件或多目录会按压缩包名称创建 Mod 文件夹。

### English

- Aligned the information area with the main panels.
- Fixed shortcut and description field colors in dark mode.
- Added archive drag-and-drop extraction in the second-level panel.
- Preserved a single archive root folder, or created a mod folder for loose or multiple roots.

## v2.2.6

### 中文

- 将第一层“新建”和“重命名”改为模块右上角的小图标按钮。
- 将第二层“删除 Mod”改为模块右上角的小图标按钮。
- 为图标按钮增加悬浮提示和无障碍名称。
- 优化模块标题和操作区排版。

### English

- Moved first-level New and Rename actions to compact top-right icon buttons.
- Moved second-level Delete Mod to a compact top-right icon button.
- Added tooltips and accessibility names to icon buttons.
- Refined panel headers and action layouts.

## v2.2.5

### 中文

- 新增第一层文件夹创建功能。
- 新增第一层文件夹重命名功能。
- 新增删除选中第二层 Mod 的功能。
- 删除源 Mod 前增加确认弹窗，降低误删风险。

### English

- Added first-level folder creation.
- Added first-level folder rename.
- Added deletion of the selected second-level mod.
- Added a confirmation dialog before source-mod deletion.

## v2.2.4

### 中文

- 快捷键录入新增符号键支持，修复 `/` 等按键显示为数字的问题。
- 快捷键说明明确支持单键、组合键和符号键。
- 压缩包导入目标改为当前第一层分类。
- 新增 `.7z`、`.tar`、`.gz`、`.tgz`、`.bz2` 和 `.xz` 导入。
- 新增第一层文件夹搜索。
- 底部署名文案改为“工具作者”。

### English

- Added symbol-key capture and fixed `/` and similar keys appearing as numeric codes.
- Clarified support for single keys, combinations, and symbol keys.
- Changed archive import to target the current first-level category.
- Added `.7z`, `.tar`, `.gz`, `.tgz`, `.bz2`, and `.xz` import.
- Added first-level folder search.
- Changed the footer label to Tool Author.

## v2.2.3

### 中文

- 移除第二层列表名称后的数字列，只保留名称和复制状态。
- 长 Mod 名称改为单行省略显示，减少布局挤压。
- 快捷键与描述宽度调整为约 `1/3` 和 `2/3`。
- 修复快捷键输入重复字符的问题，并支持单键或组合键。
- 将路径名称改为“Mod 存储文件夹”和“目标文件夹”。

### English

- Removed the trailing number column from the second-level list.
- Added single-line ellipsis trimming for long mod names.
- Adjusted shortcut and description widths to approximately `1/3` and `2/3`.
- Fixed duplicate shortcut input and supported both single keys and combinations.
- Renamed path labels to Mod Storage and Target Folder.

## v2.2.2

### 中文

- 新增中文和英文界面切换。
- 调整布局，减少文本拥挤和说明裁切。
- 在预览图下增加每个 Mod 独立的链接模块和快速访问按钮。
- 固定预览区域尺寸，避免切换图片时界面跳动。
- 配置文件新增语言和 Mod 链接保存。

### English

- Added Chinese and English interface switching.
- Refined the layout to reduce text crowding and clipping.
- Added a per-mod link panel and quick-access button below the preview.
- Fixed the preview area size to prevent layout jumps.
- Added language and mod-link persistence.

## v2.2.1

### 中文

- 修复 README 和中文使用说明的 UTF-8 编码问题。
- 改进外层启动器启动 WinUI 3 主程序的行为和错误提示。
- 整理 GitHub 上传目录和用户发布包。

### English

- Fixed UTF-8 encoding in the README and Chinese user guide.
- Improved the outer launcher's WinUI startup behavior and error reporting.
- Cleaned up the GitHub source and user release layouts.

## v2.2

### 中文

- 完成 WinUI 3 图形界面迁移，采用更接近 Windows 11 Fluent 的视觉样式。
- 支持两层 Mod 目录浏览和第二层 Mod 整体复制或移除。
- 新增复制进度显示。
- 支持 ZIP 导入、图片预览和拖放图片设置预览。
- 每个 Mod 可保存最多 10 行快捷键与功能说明。
- 支持外部启动器路径配置与快速启动。
- 支持浅色和深色主题。
- 新增作者署名、版本信息、README、使用说明和许可证。

### English

- Completed the WinUI 3 migration with a Windows 11 Fluent-inspired interface.
- Added two-level mod browsing and whole-folder copy/remove toggling.
- Added copy progress reporting.
- Added ZIP import, image previews, and drag-and-drop preview assignment.
- Added up to 10 shortcut/action rows per mod.
- Added external launcher configuration and quick launch.
- Added light and dark themes.
- Added author credit, version metadata, README, user guide, and license.
