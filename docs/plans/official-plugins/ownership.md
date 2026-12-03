# 基线功能归属

## 当前入口索引 · 2026-12-03 清理分支

以下原版主表和阶段记录保留历史语境，不作为当前编译消费者清单。当前逐文件证据及待核实项见[核心与插件清理台账](../2026-12-03-core-plugin-cleanup-inventory.md)，执行约束见[实施计划](../2026-12-03-core-plugin-cleanup.md)。

| 责任 | 当前维护入口 |
| --- | --- |
| 宿主注册、生命周期与窗口 | `src/BrimDeck/App.Plugins.cs`、`RegisteredPanelWindow*.cs`、`RegisteredPanelShell.cs`；实际宿主不构造退役 MainWindow。 |
| 业务与数据 | `plugins/official.txt` 声明的包及其模型、服务、视图工程；MonitorDraw 位于 `plugins/readings/`，MonitorLog 位于监控包。 |
| 可复用 WPF 与原生组件 | `src/BrimDeck.DesktopContracts/`；程序集归属以工程为准，保留 BrimDeck/BrimDeck.Native 命名空间不代表宿主源码链接。 |
| 通知能力 | 共享 `INoticesDesktop`，普通投递用 `desktop.Post`；缺席和激活生命周期语义沿用实施计划。 |
| 设置与资源 | 宿主 SettingsWindow.Modular、Dev 系列与各包设置视图；本轮等待设置工作合流，日程两条源码例外继续保留。 |
| 当前测试入口 | IslandChecks 经已校验包工厂取得时钟、音乐及文件数视图，真实 shell 的导航/组合在 `hosted-navigation`；WindowsTests 的阴影生命周期直接验证 RegisteredPanelShell。 |

## 原版及历史迁移记录

对应 `upstream/dev@30900738`。表中标识取自旧配置的 `DeckPage` 和 `CompactPart`。展开页的顺序、可见性、尺寸及回退入口在 `src/BrimDeck.Core/DeckPages.cs`。收起顺序、两种样式的开关及方案设置在同项目的 `Settings.cs` 和 `Profiles.cs`。下表中的桌面文件相对于 `src/BrimDeck/`。回归列给出既有测试或需要在交互桌面执行的操作。

| 目标插件 | 展开页 / 收起类型 | 界面、设置和后台入口 | 基线行为与回归用例 |
|---|---|---|---|
| 时钟 | — / Clock | `ClockFace.cs`、`MainWindow.Music.cs`、`MainWindow.CompactColumn.cs`、`SettingsClock.cs`、`SettingsMusic.cs`；`MainWindow.xaml.cs` 的分钟和秒回调 | 分别在顶部和侧边显示时间；设置预览切换秒、日期和封面色；未播放时检查颜色回退。分钟回调还驱动用量和更新，拆分时分别保留。 |
| 天气 | Weather / Weather | `WeatherPanel.cs`、`WeatherView*.cs`、`SettingsWeather*.cs`、`WeatherData.cs`、`WeatherLive.cs`、`WeatherNotices.cs`；`App.UpdateChecks.cs` 的唤醒事件 | 按地点和来源共享采集，最后一个视图释放租约。检查恢复时刷新、缓存预览、隐藏页面仍可报警。`WeatherPageTests`、`WeatherCacheTests`、`WeatherPreviewChecks`。 |
| 通知与历史 | Notices / Notices | `NoticeCenter.cs`、`Native/NoticePipeServer.cs`、`MainWindow.Notice*.cs`、`SettingsNotices*.cs`；`ApplySettings` 启动系统通知、闪动和聊天来源、WSL、声音、历史保存及定时通知，`Dispose` 释放 | 检查筛选、重放、操作、横幅恢复和历史落盘。CLI 的 notify、timer、stopwatch、event 共用旧协议。`NoticeProtocolTests`、`NoticePanelTests`、`NoticeBannerRegistryTests`。 |
| 日程 | Agenda / Agenda | `AgendaCenter.cs`、`MainWindow.Agenda.cs`、`MainWindow.CompactAgenda.cs`、`SettingsAgenda.cs`；应用启动绑定 `Agenda.Notices`，退出刷新 agenda.json，停止保存、重试和提醒定时器 | 隐藏展开页后提醒仍到达；通知不可用时仍可编辑与保存。`AgendaTests`、`AgendaStripTests`、`AgendaReminderTests`。 |
| 邮件 | — / — | `MailCenter.cs`、`SettingsMail.cs`；每个配置的账户由 `ApplySettings` 管理连接，`Dispose` 停止监看并释放 HTTP 客户端 | 收件触发通知；独立验证账户状态、重新连接和停用。`MailTests`。 |
| Agent | — / Agents | `AgentCenter.cs`、`MainWindow.AgentStrip.cs`、`MainWindow.CompactAttention.cs`、`SettingsAgents*.cs`；通知管道转交会话，跟踪转录和交互审批 | 基线枚举保留 Agents，但 `CompactParts.Normalize` 从排序中删除它，会话合并显示在 Notices 位置。保留原布局，另测关闭通知插件后旧 hook 仍可更新会话。审批超时、关闭均不得产生同意。`AgentHookTests`、`AgentApprovalButtonsTests`、`AgentShowTests`。 |
| AI 用量 | Usage / Rings | `UsageSynchronization.cs`、`MainWindow.SourceMenu.cs`、`SettingsApplications.cs`、`SettingsProviders.cs`、`SettingsPricing.cs`；Core 的 `UsageService`、`UsageLastSeen`、`Pricing`；`App.OnStartup` 注入凭据和各账户，订阅 `BackgroundReadFinished` | 主窗口持有自动刷新时钟，副屏复用读数；检查手动刷新、迟到结果、实例 ID、定价和密钥引用。`UsageStartupTests`、`UsageLastSeenTests`、`ConfiguredProviderTests`。 |
| 音乐 | Music / Music、Equalizer | `MainWindow.Music*.cs`、`Native/MediaSessions.cs`、`SettingsMusic.cs`、`SettingsGestures.cs`；`App.StartMedia`、媒体事件、歌词、音频需求及延迟释放 | 切换播放器、拖动控制、歌词/封面、系统音频均衡器；最后一个请求方退出后释放媒体会话、歌词和音频设备。`MediaRoutingTests`、`EqualizerModeTests`、`BrimDeck.MediaTests`。 |
| 系统监控 | Monitor / Monitor | `Native/SystemSampler.cs`、`SettingsMonitor*.cs`、`SettingsSensors.cs`；`App.PresentMonitor`、`UpdateMonitorExtras`、`SensorGuard`、电源预热、延迟释放、独立 BrimDeck.Sensors 服务 | 合并窗口的页面/收起需求；关闭最后一个窗口需求后核对采样；单测增强服务与无权限回退。`MonitorStartupTests`、`SensorStopTests`、`SensorGuardChecks`。 |
| 设备电量 | Devices / Devices | `Native/DeviceBatteries.cs`、`SettingsDevices.cs`、`DeviceNotices.cs`；`App.UpdateDeviceDemand`、显示电源变化、设备读数和电量趋势持久化 | 多窗口共享读取，检查热插拔、轮询、低电提醒、时间估计、退出保存与释放。`DevicePollingTests`、`DeviceArrivalsTests`、`DeviceChecks`。 |
| 剪贴板与文件中转 | Clipboard / Transfer | `ShelfService.cs`、`MainWindow.Shelf*.cs`、`SettingsShelf*.cs`、`Native/ClipboardWatch.cs`、拖放/粘贴助手；启动调用 `Shelf.Apply`，退出调用 `Exit` 和 `Dispose` | 检查本地记录、文件拖放和粘贴；关闭同步后三者可用。`ShelfTests`、`DropRelayChecks`、`PasteInputChecks`。 |
| 跨设备同步 | — / — | `ClipboardSyncService.cs`、`SettingsClipboardSync.cs`、`SettingsSyncDialogs.cs`；启动和修改设置时应用连接，停止 LAN、取消文件请求及后台任务，释放剪贴板监听 | 中转缺席时停止依赖操作；重复启停和断线后保留配对。`ClipboardSyncTests`、`LanPairingTests`。 |
| 主题资源 | — / — | Core 的 `PanelThemes.Files.cs`、桌面 `SettingsThemes.cs`、`SettingsThemeEditor.cs`；宿主应用主题、监听系统外观与明暗时刻 | 随包主题在编辑器和预览中可选；测试无资源包时的宿主基础样式。`PanelThemeTests`、`ThemeCoverageTests`、`ThemeCardChecks`。 |

## 跨插件入口

| 入口 | 宿主或插件的责任与核对方式 |
|---|---|
| 启动、重新启动、退出 | `Program.Main` 的命令行分流在创建 WPF 应用前运行。`App.OnStartup` 创建服务和各屏窗口；`ExitApplication`、`OnExit` 负责取消、保存、解绑和释放。单实例设置事件、显示器、托盘、语言、窗口规则、内存策略、更新和写盘留在宿主。 |
| 导航、设置与预览 | `MainWindow.xaml`、`MainWindow.PageSwitch.cs`、`SettingsWindow.cs` 的导航分发和“恢复默认”分支都引用业务项。横排入口在 `MainWindow.Music.cs`，侧边在 `MainWindow.CompactColumn.cs`。逐项检查页面顺序、悬停默认页、尺寸、预览、数据变更和最后一页撤销后的焦点。 |
| 全局快捷键 | `App.Hotkeys.cs` 的 Hide、Expand、Resize、Move、ClickThrough、HoldClickThrough、OpenSettings、CycleStyle、LineStyle、NextProfile 留在宿主。Page1–Page10 查打开的面板，其次查指针所在屏幕，最后取主面板。Refresh 属于用量，Notices 属于通知。`SettingsHotkeys.cs`、`HotkeyTests`、`PanelKeyboardTests`。 |
| 系统托盘与方案 | `Native/TrayIcon.cs` 支持隐藏/显示、穿透、方案、设置和退出；`App.Profiles.cs` 与 `Profiles.GlobalKeys` 管理多屏绑定、自动切换和全局共享。检查缺包下切换、保存及再次安装后恢复。`ProfileTests`、`DisplayLayoutTests`。 |
| 外部命令 | `BrimDeck.Protocol/BrimCommandLine.cs`、`NotifyCli.cs`、`NoticeWire.cs` 被 CLI、Notify 和 WslAgent 使用。保留 status、run、旧通知命令、hook 与 agent report 的结果。分别测试送达(0)、参数错误(1)、拒绝(2)、未运行或无响应(3)、取消(4)、超时(5)。run 传回子进程退出码。`BrimCliTests`、`NoticeWslOpsTests`。 |
| 助手与卸载 | `Program.cs` 的播放器管理、帧率授权、传感器设置、粘贴/拖放助手分属对应插件；便携更新属于宿主。`--restore-banners` 是卸载器兼容入口，需在零插件时还原，并传回恢复结果。 |
| 备份与发行 | `App.Backup.cs`、`SettingsBackup.cs`、Core 的 `ConfigBackup.cs` 管理导入、导出及导入前备份。`installer/BrimDeck.iss`、`scripts/Publish-Release.ps1`、`scripts/PortablePackage.ps1`、`.github/workflows/release.yml` 决定安装/便携发行内容。回归覆盖 `ConfigBackupTests`、`PortableUpdateTests`、`InstallerUpdateTests`。 |

## 通知插件阶段验收

| 能力 | 当前所有者与覆盖范围 |
| --- | --- |
| Windows 通知、WSL、任务栏闪烁 | 官方通知包创建、配置和释放来源。独立面板通过包内路由接收 CLI 和 WSL 消息，兼容窗口沿用其队列和历史视图。 |
| 聊天公开界面 | 官方通知包观察飞书横幅及飞书、微信、钉钉的来电窗口，按现有来源开关启停。用户可在通知中接听或拒接。 |
| 聊天私有来源 | 旧窗口保留原有微信私聊和钉钉本地加密数据库读取分支。独立包使用系统通知、任务栏和公开窗口。 |
| 历史和交互 | 官方通知包负责目录校验、DPAPI、合并、排序写入和关闭冲刷。独立面板提供通知操作、选择题和计时提醒，在锁屏、暂停或专注时抑制展示。兼容窗口仍负责原有富呈现、声音、解锁汇总和完整通知设置。 |

## 监控与设备电量阶段验收

| 能力 | 当前所有者与覆盖范围 |
| --- | --- |
| 监控 | `brimdeck.monitor` 持有采样线程、性能计数器、GPU、磁盘、温度、功率、帧率、热重启保护及采样需求。独立面板使用原有曲线、进程交互与自定义网格。增强传感器服务的安装、授权和签名验证留在桌面宿主。 |
| 设备电量 | `brimdeck.devices` 持有 HID、蓝牙、手柄、串口及本地设备来源、首次探测保护、充电趋势和到达提醒。卡片、折叠电量环和无设备状态沿用同一份绘制控件。 |
| 验收 | 实际 WPF 宿主监控 12 项与设备 11 项通过，原生采集专项 10 项通过。专项验证同一窗口的重复请求、两窗口共享、撤回一处后继续、停用后停止与重新启用。这些是单屏上的两个请求，物理双屏留待另一台机器。 |
| 兼容展示 | 历史桌面仍编译两个包的绘制控件以保留既有页签、预览、通知图标与设置交互。独立设置从插件贡献打开，原桌面保留完整布局与设备规则编辑。 |

## 发行清单中的实际归属

下表的包名均以 `brimdeck.` 开头，源码位于仓库的 `plugins` 目录。零插件时，宿主负责窗口、方案、管理、备份入口和基础主题。[实宿主回归记录](regression.md)

| 包 | 独立运行时的所有者职责 |
| --- | --- |
| `clock`、`weather` | 时钟格式、渲染与预览。天气地点与来源、共享采集、缓存、预警和天气页。 |
| `notices`、`agent` | 通知来源、筛选、历史及协议处理。Agent 会话、交互审批及旧 hook 消息。两者按需共享一个宿主监听器。 |
| `agenda`、`mail` | 日程存储和提醒，邮件账户与收取。通知插件缺席时保留各自的数据和设置。 |
| `usage`、`music` | 用量来源、调度、手动刷新、凭据引用与明细。音乐的 Windows 媒体会话、控制、歌词、封面及音频采样。 |
| `monitor`、`devices` | 系统采样和电量读取，按窗口需求共享并释放原生资源。 |
| `shelf`、`sync` | 中转持有本地记录与文件，向同步提供工作区。同步持有连接和配对状态，依赖撤回时停止。 |
| `themes` | 提供九个可撤回的主题资源。宿主保留两种基础配色和主题选择。 |
| `compatibility` | 注册原 WPF 桌面入口标识，切换后须重启。完整旧窗口、部分业务设置和第三方专属适配仍由桌面工程编译。第 5 节的移除条件仍未满足。 |
