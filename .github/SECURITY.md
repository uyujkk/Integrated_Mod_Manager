# 安全策略 / Security Policy

[中文](#中文) | [English](#english)

## 中文

### 支持版本

安全修复只保证应用到最新发布版本。报告前请先确认问题能在 [最新 Release](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest) 中复现。

状态槽位和组合预设会在用户确认后写入选定加载器的 `d3dx_user.ini`，EFF 仓库则写入各 Mod 的 `state.ini`，写入前先备份。这些文件可能包含多个 Mod 的状态和个人路径，不要公开整文件。管理器不访问游戏进程内存，也不自行注入游戏；EFMI 和 EFF 是第三方加载器，使用第三方 Mod 有账号风险。

第三方程序（EFF、EFF 作者的检查工具、转换插件使用的 Endfield Studio 等）只在用户确认后从各自作者的发布页下载。插件是独立运行的程序，不加载进管理器。AI 工具接口默认关闭，不开放网络端口，只有同一 Windows 用户可以连接，转换和修改都需在窗口中确认。

内置终末地启动会改变正常的启动链，确认风险后才会启用，见[终末地启动](../docs/guides/zh-CN/终末地启动.md#风险)。

### 报告安全问题

请不要在公开 Issue 中发布可直接利用的漏洞细节、个人路径、访问令牌或用户数据。如果仓库已启用 GitHub Private Vulnerability Reporting，请优先使用 Security 页面中的私密报告入口；否则请先创建一个不包含漏洞细节的普通 Issue，请求作者提供私密联系方式。

报告建议包含：

- 受影响的版本与 Windows 版本。
- 可复现的最小步骤。
- 预期结果和实际结果。
- 影响范围与可能的利用条件。
- 已脱敏的日志或示例文件。

请不要测试不属于你的系统、绕过第三方服务权限，或在报告前公开漏洞利用方式。

## English

### Supported Versions

Security fixes are guaranteed only for the latest release. Confirm that the issue reproduces in the [latest GitHub Release](https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest) before reporting it.

State slots and combination presets write to the chosen loader's `d3dx_user.ini` after confirmation, or to each Mod's `state.ini` in an EFF repository, with a backup first. These files may contain several Mods' values and private paths; do not publish them in full. The manager does not access game memory and injects nothing itself; EFMI and EFF are third-party loaders, and using third-party Mods carries an account risk.

The integrated Endfield launch changes the normal launch chain and is used only after the risk was confirmed; see the [launch guide](../docs/guides/en/Endfield-Launch.md#risks). Third-party programs (EFF, its author's checking tools, and Endfield Studio and others used by the conversion plugin) are downloaded from their authors' releases only after the user agreed. Plugins run as programs of their own and are never loaded into the manager. The AI tools interface is off by default, opens no network port, can be reached only by the same Windows user, and asks in the window before anything is converted or changed.

### Reporting a Vulnerability

Do not publish directly exploitable details, personal paths, access tokens, or user data in a public issue. If GitHub Private Vulnerability Reporting is enabled, use the private reporting option on the Security page. Otherwise, open a public issue without vulnerability details and ask the maintainer for a private contact method.

A useful report includes:

- The affected app and Windows versions.
- Minimal reproduction steps.
- Expected and actual behavior.
- Impact and required exploitation conditions.
- Sanitized logs or sample files.

Do not test systems you do not own, bypass third-party permissions, or disclose exploit details before the report is addressed.
