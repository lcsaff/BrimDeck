# 插件契约、权限与设置入口审计

审计日期：2026-12-03。范围：公开 SDK 1.0.0 / 协议 1、全部 13 个官方插件，以及独立 Hy-MT2 插件。本文依据当前仓库代码；第三方公开 SDK 与官方进程内适配器是两套不同的能力边界。

按实际提供方与调用方向拆分的逐接口清单见 [核心 / 插件 / 第三方开放矩阵](contracts-by-provider.zh-CN.md)：80 个进程内接口逐项列出，其中 10 项主要由核心向插件提供、31 项是插件业务服务及适配器、39 项是插件实现的扩展回调。调色与跑马灯同时存在核心和插件实现，正文已明确标注。下文的能力分组不代表实现都属于核心。

## 管理页与设置页

插件管理页只负责安装、导入、版本与运行状态、启停、重试、卸载，以及卸载时是否删除插件数据。不得渲染插件设置表单、业务命令、热键执行按钮或热键编辑器。业务设置由插件的 `settings` 贡献进入独立插件设置页；业务操作通过页面、紧凑入口、工具栏或热键执行。编辑器中的翻译输入、语言选择等操作仍属于业务页面。

本次发现宿主 `PackageList.Refresh` 为所有 Settings 贡献重复添加链接，为所有 Command/Hotkey 贡献添加执行按钮，并额外为第三方热键添加编辑框。它绕过已有设置导航，造成重复入口和错误的职责归属。现已删除这两组贡献渲染循环，保留包生命周期操作与原有独立设置路由。

| 插件 | 原管理页中的重复设置贡献 | 原额外业务按钮 | 设置的正常位置 |
|---|---|---|---|
| brimdeck.clock | clock.settings | 无 | 收起外观中的时钟设置 |
| brimdeck.weather | weather.settings | 无 | 天气设置 |
| brimdeck.notices | notices.settings | notices.open-key | 通知：通用、应用 |
| brimdeck.agenda | agenda.settings | 无 | 计划：日程与待办 |
| brimdeck.mail | mail.settings | 无 | 邮箱 |
| brimdeck.agent | agent.settings | 无 | Agent |
| brimdeck.usage | usage.settings、usage.prices | usage.refresh、usage.refresh-key | AI 用量：配额与统计、模型价格 |
| brimdeck.music | music.settings | 无 | 音乐：样式、播放器、快捷操作 |
| brimdeck.monitor | monitor.settings | 无 | 系统监控：显示与读数、增强传感器 |
| brimdeck.devices | devices.settings | 无 | 设备电量：设备设置 |
| brimdeck.shelf | shelf.settings | 无 | 中转站：页面布局、剪贴板、文件中转 |
| brimdeck.sync | sync.settings | 无 | 剪贴板同步 |
| brimdeck.themes | themes.settings | 无 | 面板主题 |
| hymt2.translator | hymt2.translator.settings | open、ocr、open-hotkey、ocr-hotkey；另有两个热键编辑框 | 翻译连接与设置（服务地址、密钥、服务发现、两个热键） |

官方贡献在表中省略 `brimdeck.` 前缀。13 个官方插件共有 14 个重复设置链接和 3 个业务按钮。它们的注册和正常业务入口保留。Hy-MT2 自己的设置页已经读写 `hotkey.<贡献ID>`，无需管理页重复编辑器。当前 SDK 没有查询热键注册冲突状态的 RPC。

## Hy-MT2 启动错误的证据

实际运行宿主位于 `D:/Users/BuildPC/Desktop/BrimDeck`。其外部包索引显示：

- ID：`hymt2.translator`，版本 `1.2.0`。
- 来源：`D:/Projects/hy-mt2-widget/artifacts/final4/broken/hymt2-1.2.0.brimplugin`。
- 包摘要：`cd994e6044330748e75b5cd8c84a55f9e68dcae0bf282c9eee022175c8683c8f`。
- 已安装 `HyMt2.Plugin.dll` 与该故障样本的 DLL 摘要相同：`BE6207D143240E759C93F73209F929C0B6CD076E396814D28A40BC9E343433E0`。

该测试包以 `BROKEN` 编译，入口在连接管道前直接 `return 17`，用于验证更新回滚，因此触发 `Plugin exited before connecting.`。把故障样本以较高版本号和普通安装包形式放在易混淆的交付位置是交付缺陷。纠正包为正常编译的 `1.3.0`，可通过现有升级事务替换 `1.2.0`，无需清空插件配置。旧封存交付物保持原样用于追溯，新纠正交付不包含故障包。

## 第三方公开 SDK：全部宿主能力

作者派生 `PluginBase`，通过 `PluginProcess.RunAsync(plugin, cancellation)` 接入。下列是全部业务宿主 RPC；没有通过字符串额外解锁的隐藏业务服务。

| API / 回调 | 可调用、可读取 | 可修改及边界 |
|---|---|---|
| InitializeAsync(context, cancellation) | 激活后取得当前会话 Context | 初始化自己进程内的服务；可调用下面的 RPC |
| ExecuteAsync(command, arguments, cancellation) | 接收本包注册命令及 JSON 参数 | 返回 JSON 结果，或调用本包业务操作；支持取消 |
| PageAsync(PluginPageEvent, cancellation) | contributionId、pageInstanceId、event、controlId、value、generation | 接收 snapshot/edit/select/click/focus/visible/hidden，更新自己的页面模型 |
| StopAsync() | 收到退出生命周期 | 释放本包资源；宿主对失联/超时进程有终止处理 |
| ReadSettingsAsync() | 本包全局 JSON 设置快照 | 无；当前没有宿主 profile 参数 |
| WriteSettingsAsync(JsonObject) | 无额外读取 | 替换本包全局 JSON 设置；不是字段补丁，作者需合并并发写入；不能通过 RPC 指定其他包 |
| ReadCredentialAsync(key) | 本包 key 对应凭据 | 无；key 限字母、数字、下划线、点、连字符，1–128 字符 |
| WriteCredentialAsync(key, value) | 无额外读取 | 写入/清除本包凭据，宿主以 DPAPI CurrentUser 加密保存 |
| LogAsync(category, diagnosticId) | 无 | 输出诊断类别/标识；分别限 1–64 / 1–128 字符的安全标识，不接收自由文本日志 |
| ShowPageAsync(contributionId, focusControl) | 无 | 打开本包声明的 page，可指定初始焦点；不能打开别包 page 或 settings 路由 |
| TogglePageAsync(contributionId) | 无 | 本包页已打开时收起，否则打开 |
| CopyAsync(text) | 不提供读取剪贴板 API | 写系统剪贴板文本；此处是有意的跨应用副作用 |
| UpdateAsync(pageInstanceId, generation, controls) | SDK 内部保留规范状态/序号以供快照 | 修改该页面控件的 Value、Append、Enabled；没有任意 WPF 树或宿主设置修改 API |

`PluginPageEvent` 与 `PluginControlUpdate` 是页面数据契约。页面实例 ID 隔离页面模型，不等于宿主配置方案 API。旧 generation 的更新被丢弃；序列有缺口时宿主重新取快照。错误只返回稳定类别，不透出任意异常正文。

可声明的贡献只有：`page`（展开业务页）、`compact`（紧凑入口，可指向本包 page）、`settings`（独立插件设置页）、`command`（命令）、`hotkey`（宿主全局热键及默认组合）。不支持第三方的 prompt/background/theme/tray-command/indicator 贡献。settings 控件必须放在 settings 声明中，不得注入包管理视图。

可声明的控件只有：`columns`、`group`、`input`、`output`、`select`、`button`、`status`。支持稳定 ID、标签、初始值、选项、子控件、多行、secret 输入和本地 gesture。`output` 为只读输出，secret 请求密码框；作者不可将秘密回传为状态或日志。布局由宿主创建，第三方不取得宿主 WPF 对象。

辅助公开 API：`PluginWire.ReadAsync/WriteAsync`（有界帧读写）；`PluginManifest.Parse/Validate/ValidateId`（清单验证）；`PackagePath.Validate`（路径验证）；`PackageArchive.Preview/Verify/Pack`（预览、校验、打包）。数据类型包括 `PluginManifest`、`PluginContribution`、`PluginControl`、`ProtocolRange`、`PackageFile`、`VerifiedPackage`、`PluginMessage`、`PluginException`、`PluginLimits`、`PluginJson`。这些工具不增加宿主业务权限。

传输包络包含 v/type/activationId/requestId/pageInstanceId/generation/sequence/payload/error。握手 hello/welcome 校验一次性令牌、当前用户管道、PID 和协议；之后支持 initialize/command/snapshot/page-event/state/result/cancel/stop。令牌通过进程环境传入，不放命令行。限制：清单 256 KiB、消息 1 MiB、包 128 MiB、解压 512 MiB、4096 文件、128 贡献、每贡献 256 控件、8 层 UI、32 层 JSON。路径、文件摘要、归属 ID 和保留官方 ID 经过验证。

公开 SDK **没有**读取全量宿主设置、跨包设置/凭据、Provider 查询、剪贴板读取、文件/HTTP代理、命令执行代理、进程提权、任意 WPF 注入、任意系统通知访问等 RPC。

## 进程内契约的能力分组（实现归属见单独矩阵）

`BrimDeck.PluginContracts` 有 5 个接口；`BrimDeck.DesktopContracts` 有 75 个接口。这 80 个接口属于完全信任的进程内适配器，不是第三方管道公开 API。完整声明见本文附录，包含每个方法、属性、事件和默认实现，并链接源文件。

| 契约组 | 接口与可操作范围 |
|---|---|
| 基本生命周期（5） | IOfficialPlugin：Activate；IPluginContext：注册贡献、拥有资源、跟踪任务、发布状态、读包资源/外部文件只读租约、按包按 profile 读写设置；IPluginViews：可见性；IPluginCommands：命令；IPluginBackupCollections：导出/导入业务行 |
| 平台与设置（5） | IPluginImportNotes、ICompactVisibility、IDesktopSettingsValidator、IDesktopBinding、IDesktopPlatform：完整设置/方案/数据目录、保存/应用方案、凭据 facade、跨包 Provider(s)、提示、URL、日志、管道路由、进程识别、粘贴目标、设置导航、Reveal、收起与输入焦点 |
| 视图与设置（23） | IDesktopViewFactory、IDesktopToolbarContent、IDesktopToolbarState、IDesktopPageInteraction、IDesktopSurfaceBackdrop、IDesktopNativeWheel、IDesktopPageLayout、IDesktopViewState、IDesktopPagePresentation、IDesktopSettingsPlacement、IDesktopSettingsPages、IDesktopSettingsSearch、IDesktopSettingsReset、IDesktopCompactSettings、IDesktopIndicatorVisibility、IDesktopSettingsControls、IDesktopCompactView、IDesktopCompactLeadingView、IDesktopSettingsNavigation、IDesktopPageNavigation、IDesktopDropContribution、IDesktopPageDrop、IDesktopSettingsNavigationSection：原生 WPF、工具栏、尺寸、装饰、焦点/滚轮/拖放、设置字段/分组/弹窗/确认/重排/预览与重置 |
| 基础展示（9） | IDesktopIconSource、IDesktopPromptSurface、IDesktopPromptVisual、IDesktopPromptReceiver、IDesktopCommandState、IPanelControls、IPanelMarquee、IPanelPalette、IPanelPresentation：图标、提示展示/覆盖/租约/跳转、命令状态、菜单、文字、按钮、调色、动画、跑马灯 |
| 日程、Agent、同步、邮箱、音乐（12） | IAgendaDesktop、IAgendaViewHost、IPlannerPage、IAgendaData：日程数据/编辑/通知/保存；IAgentSessions、IAgentDesktop：会话/管道/历史 Forget/Clear/恢复/应答；IDesktopDialogServices：对话框外观；IClipboardSyncDesktop、IClipboardSyncSessions：文件夹/局域网端点/连接和同步设置；IMailDesktop、IMailConnections：邮箱状态/重试/微软登录/设置；IMusicDesktop：媒体会话、播放控制/跳转/模式、音频捕获与电平 |
| 通知（12） | INoticeMessageHandler、IWindowsNoticeSource、IWslNoticeSource、INoticeQuiet、INoticesDesktop、IDesktopNoticeSettingsData、IDesktopCompactAttention、IDesktopNoticeMarkSource、IDesktopNoticePageAddons、IDesktopNoticePageAddon、INoticeSounds、INoticeArchive：通知管道、读取/删除系统通知、请求系统访问、启动通知应用、WSL 收发、安静状态、动作/回复/通话/关闭/Post、声音、历史保存/删除/重试 |
| 系统读数（4） | IMonitorDesktop、IMonitorSampler、IDevicesDesktop、IDeviceBatteries：CPU/内存/磁盘/显卡/传感器/电池读数、采样需求和周期、预热、显卡选择、停止恢复 |
| 剪贴板与文件（6） | IDesktopFileShare、IClipboardListener、IPasteTarget、IShelfPlatform、IShelfDesktop、IShelfWorkspace：文件分享/接收、剪贴板监听/写入、前台目标/权限比较/粘贴及提权粘贴流程、完整中转站数据和文件/图片/分类增删改、远端文本图片接收、保存 |
| 天气（4） | IWeatherLease、IWeatherViewHost、IWeatherPage、IWeatherDesktop：城市与偏好、天气/位置/缓存、探测/搜索/解析/定位、页面与徽标、获取/释放数据租约 |

重要的可变返回值：`IDesktopPlatform.Settings/Profile/VisibleSettings` 暴露完整可变 `DeckSettings`；`Save/SaveProfile/ApplyProfile` 能保存宿主及其他插件字段；`DataDirectory` 是整个应用数据目录；`Provider<T>/Providers<T>` 可取得其他活动包的业务对象。`IDesktopSettingsValidator.Validate` 也接收全量设置。因此只有 IPluginContext 的按包设置 facade，并不能限制一个持有 IDesktopPlatform 的官方插件。

返回类型还间接暴露 Core 的 `IProviderSecrets`（Read/Write/Delete）、`IThemePreferencesProvider/IThemePreferences`（主题获取、匹配、捕获/还原）、`IAgendaBook`（日程/待办/笔记完整增删改）、`INoticeInbox`（列表/查找/标记已读）。凭据 facade 按清单 CredentialIds/CredentialCollection 及其他包声明做逻辑归属过滤；这不阻止同进程代码自行访问文件、原生 API 或反射。

## 实际 Windows 权限

第三方 exe 与官方插件都不是操作系统沙箱。第三方虽不持有进程内适配器，但可自行使用 .NET、Win32、HTTP、文件 API，读写当前用户可访问的路径、联网、创建进程/窗口、访问该用户可用的 OCR、剪贴板和系统资源；Hy-MT2 的网络请求和截图 OCR 正是插件自行实现的能力，不是 SDK 的 HTTP/OCR RPC。

当前没有按能力动态授权清单、文件系统隔离、网络隔离或其他用户身份。DPAPI CurrentUser 是同 Windows 用户下的加密存储，不是对同用户恶意进程的隔离。包摘要只校验内容，author 字段由包自报，不认证作者。禁用可撤销宿主贡献、取消会话并终止受管进程，不保证撤销插件已经完成的文件/网络副作用；更新回滚只覆盖宿主管理的包与配置/凭据事务。

因此：可以把公开 RPC 的归属校验视为防误用边界，不能把它描述成对不可信插件的权限沙箱。

## 完整声明附录

[查看全部接口、SDK 类及传递 record 回调的源码声明快照](contracts-api-reference.md)。该快照覆盖 80 个进程内接口，不省略接口中没有 public 关键字的成员。
