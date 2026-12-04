# 核心与插件契约归属及第三方开放矩阵

依据 2026-12-03 当前实现核对，公开 SDK 为 1.0.0 / 协议 1。本文把此前混排的 80 个进程内接口按**当前提供方与调用方向**分开。源文件和完整方法签名见 [完整声明](contracts-api-reference.md)，安全边界见 [权限审计](contracts-and-permissions.zh-CN.md)。

这里的“提供方”指当前谁实现服务或回调，不指接口放在哪个程序集；接口也可由其他实现者实现。`Core` 中定义的业务接口不等于核心实现业务。下文的“核心”包括宿主 UI 和 PluginHost 运行时。

**开放情况的读法：这 80 个进程内接口本身均未向第三方 SDK 直接开放。** 表内“部分对应”仅指 SDK 另有范围更小的 API，不代表第三方能取得该接口对象、传入 WPF 对象或调用其他未列出的方法。“未开放”指没有受支持的 SDK 契约，不代表无沙箱的原生进程在 Windows 上做不到同类操作。

## 核心向插件提供的服务：10 个主要契约

| 契约 | 当前实现 → 调用方 | 能调用 / 读取 | 能修改 / 影响 | SDK v1 对应能力 |
|---|---|---|---|---|
| `IPluginContext` | PluginHost 的 PluginActivation / 更新探测上下文 → 官方插件 | PluginId、Lifetime、读取验证包资源、外部文件只读租约、本包按 profile 设置 | 注册本包贡献、发布状态、拥有资源、跟踪任务、写本包设置 | 部分对应：清单注册贡献、Read/WriteSettingsAsync（仅本包全局）、UpdateAsync；没有 profile 设置、宿主资源租约 API |
| `IDesktopPlatform` | 宿主 DesktopPlatform → 官方插件 | Dispatcher、全量 Settings/Profile/VisibleSettings、整个应用 DataDirectory、凭据 facade、跨包 Provider(s)、进程身份、面板服务 | Save/SaveProfile/ApplyProfile、展示/撤回提示、打开 URL、注册通知管道、打开设置/业务页、收起面板、刷新外观、输入焦点 | 部分对应：本包设置/凭据、受限诊断日志、本包 page 打开/切换；全量设置、Provider、URL、管道、通用导航等未开放 |
| `IDesktopSettingsControls` | 宿主 SettingsWindow.FormControls → 官方插件设置视图 | 标准字段、字体/样式/画刷、分组、帮助、选择器、弹窗布局 | 构造宿主样式的表单、显示状态/确认、预览选项、切换内容、重排；字段回调由插件执行实际保存 | 部分对应：manifest 的声明式 settings 控件；不能取得此对象、提交任意 WPF 或调用其弹窗/预览/重排方法 |
| `IDesktopPromptSurface` | 宿主 RegisteredPanelWindow.PromptSurface → 插件提示视图 | Owner、完整面板 Settings、几何/DPI、紧凑区边界、关闭和几何事件 | 紧凑区淡出、遮盖、提示租约、打开页面 | 未开放；SDK 的普通 ShowPage 不包含提示 surface/租约能力 |
| `IDesktopDialogServices` | 宿主 DesktopDialogServices → 官方插件 | 应用后的对话框颜色 | 给传入 Window 应用外观 | 未开放 |
| `IPanelControls` | 宿主 PanelControls → 官方插件视图 | 字体、颜色、对比度、代次、动画开关、文本测量 | 构造菜单、文字、按钮、分段；打开/关闭菜单、放置紧凑标签 | 未开放该控件工厂；SDK 声明式控件由宿主统一渲染 |
| `IPanelPalette` | 宿主 PanelLook → 官方插件；音乐也有 MusicPageLook 本地实现 | 颜色、圆角、代次、跑马灯背景等外观值 | 接口本身无设置写入方法 | 未开放；SDK 不读取宿主调色对象 |
| `IPanelPresentation` | 宿主 PanelPresentation → 官方插件 | 字体、DPI、动画状态、紧凑布局度量 | hover/滚动/弹出展示、进入离开动画、位移动画、创建跑马灯 | 未开放 |
| `IPanelMarquee` | 核心 PanelMarquee，或音乐插件 MusicMarquee → 使用该视图者 | Element、Text、Finished 事件 | 接口只提供视图及完成事件，没有宿主设置写入方法 | 未开放；这项不是核心独占实现 |
| `IPasteTarget` | 宿主 DesktopPasteTarget → 中转站等官方插件 | 当前/之前前台窗口、目标身份、权限比较、修饰键状态 | 激活目标、发送粘贴、发起较高权限目标的粘贴流程、释放资源 | 未开放；CopyAsync 仅写剪贴板，不等于模拟粘贴或提权 |

注意：`IDesktopPlatform.Settings/Profile/VisibleSettings` 和 `IDesktopPromptSurface.Settings` 是可变宿主设置对象，不能按“名称上属于插件”推断成只读或按包隔离。官方进程内代码取得它们后可能修改宿主或其他插件字段。

## 插件提供的业务服务与适配器：31 个契约

这些实现由对应业务包提供。核心或其他官方插件通过 Provider(s)、返回值或视图组合调用；也包含业务包内部用于解耦的接口，并不意味着每个对象都作为全局 Provider 注册。**以下 31 项全部尚未通过第三方 SDK 开放。**

| 契约 | 当前提供方 → 调用方 | 能调用 / 读取 | 能修改 / 影响 | SDK v1 |
|---|---|---|---|---|
| `IAgendaDesktop` | agenda → 核心/日程视图/其他官方集成 | Data，创建日程页面、行列紧凑视图 | Bind 绑定业务环境、创建和使用视图 | 未开放 |
| `IAgendaData` | agenda.AgendaCenter → 日程/通知集成 | Book、读写状态、路径、通知权限、待处理 Reveal、时钟 | 设置 Clock、Reveal/TakeReveal、通知稍后提醒、应用设置、Flush 保存 | 未开放 |
| `IAgendaViewHost` | agenda.AgendaViewHost → 日程页面/设置表单 | 调色、日程数据、完整 PanelSettings | 转调核心输入焦点/结束输入、保存设置、打开通知；返回的 PanelSettings 可变 | 未开放；是插件实现的核心服务适配器 |
| `IPlannerPage` | agenda.PlannerPage → 页面容器/核心页面交互 | Element、Clock、编辑保持状态 | 布局/显示/Reveal、设置时钟、Escape/编辑/Flush/关闭 | 未开放 |
| `IAgentSessions` | agent → 核心/通知等集成 | 全部/活动会话、Changed | Forget 单会话、Clear 会话历史 | 未开放 |
| `IAgentDesktop` | agent → 核心/通知等集成 | 继承会话和通知管道能力，MissingHooks、NoticeLook、PlanWait | Bind、恢复会话、记录应答、处理通知消息 | 未开放 |
| `IClipboardSyncDesktop` | sync → 同步视图/集成 | Sessions | Bind 同步环境 | 未开放 |
| `IClipboardSyncSessions` | sync.ClipboardSyncService → 同步设置/视图 | 同步目录、局域网 peer、连接状态 | SetLanPeer、Apply 更新同步行为 | 未开放 |
| `IMailDesktop` | mail → 邮箱设置/集成 | Connections、包图标字节 | Bind 邮箱环境 | 未开放 |
| `IMailConnections` | mail.MailCenter → 邮箱设置/集成 | 通知权限、账户连接状态、Changed | 应用设置、Retry、微软登录并返回令牌 | 未开放 |
| `IMusicDesktop` | music → 核心/音乐视图/集成 | 系统媒体会话、首选会话、错误/监控/捕获状态、音频峰值/频谱 | 绑定环境、设置音频捕获与电平停留、播放手势、媒体命令、进度跳转、播放模式 | 未开放 |
| `IWindowsNoticeSource` | notices.WindowsNoticeSource → 通知服务/设置 | 源状态/详情、系统通知列表、图标、接收/移除/同步事件 | Start/Stop、Quiet、刷新、删除系统通知、启动通知应用、请求 Windows 通知访问 | 未开放 |
| `IWslNoticeSource` | notices.WslNoticeBridge → 通知服务 | 各 WSL 发行版状态、收到的消息 | Apply 调整发行版集合、Send 向发行版发消息 | 未开放 |
| `INoticeQuiet` | notices.NoticeQuiet → 通知服务 | 锁屏、专注状态、安静时段、Changed | Recheck 刷新状态 | 未开放 |
| `INoticesDesktop` | notices → 核心/日程/Agent/邮箱等官方集成 | WindowsSource、Wsl、Hub、Archive、Sounds、启用/暂停/通话应答能力、提示动作 | Bind、Pause、Answer、关闭/删除提示和通知、Post 发布业务通知 | 未开放；核心普通提示与通知业务不是同一服务 |
| `IDesktopNoticeSettingsData` | notices → 自身或其他包的设置表单 | LastSeen、声音选择视图、Changed | 发 Agent 样例提示、声音选择经回调编辑配置 | 未开放 |
| `INoticeSounds` | notices.NoticeSoundPlayer → 通知服务/预览 | Looping、声音可播放性 | Loop/Once 播放声音 | 未开放 |
| `INoticeArchive` | notices.NoticeArchive → 通知/Agent 集成 | 历史状态/目录/错误、已加载 Agent 历史、变化事件 | 设置 Agent 历史/图标回调，Apply、重试/重置历史、关闭历史文件夹访问、Flush | 未开放 |
| `IMonitorDesktop` | monitor → 监控页面/设置/集成 | Sampler、电源/电池、传感器报告、磁盘/显卡列表、暂停项 | Bind、Resume 恢复采样项 | 未开放 |
| `IMonitorSampler` | monitor.SystemSampler → 监控页面/集成 | 最新快照、各传感器状态、Updated 等事件 | 改采样需求/周期/读项/扩展项、进程保留、显卡使用源、流量周期、内存计划、预热/选择显卡、Dispose | 未开放 |
| `IDevicesDesktop` | devices → 设备页面/设置/集成 | Batteries、视图/采集器数量、硬件暂停状态 | Bind、ClearPace/SavePace、Resume 恢复硬件 | 未开放 |
| `IDeviceBatteries` | devices.DeviceBatteries → 设备页面/集成 | 全部/当前电池、稳定状态、Demand、Changed | 改内存计划/采集需求、Refresh、Dispose | 未开放 |
| `IDesktopFileShare` | sync.ClipboardSyncPlugin → 中转站等官方插件 | 文件分享可用性、标签、接收入口/分享窗口状态 | Share 分享指定文件、ReceiveFiles 接收文件 | 未开放；名称含 Desktop 也不是核心实现 |
| `IClipboardListener` | shelf.ClipboardWatch → 中转站服务 | 监听实例生命周期；内容通过创建时回调传递 | IgnoreCurrent 忽略当前剪贴板、Dispose 停止监听 | 未开放 |
| `IShelfPlatform` | shelf.ShelfPlatform → shelf.ShelfService | 文件图标释放结果 | Put 写多格式剪贴板、Paste 粘贴到目标、释放文件图标和资源；使用核心 IPasteTarget | 未开放；不是核心的 Platform 服务 |
| `IShelfDesktop` | shelf → 核心/同步等官方集成 | Workspace | Bind 中转站环境 | 未开放 |
| `IShelfWorkspace` | shelf.ShelfService → 中转站/同步等集成 | 全量 ShelfData、文件大小/图标、分类、图片/缩略图/路径、剪贴板序号、目标窗口、Changed | 监听/接收远端内容、增删剪贴板条目/文件、切分类、改目标、丢弃富文本、保存、构造 DataObject、Put/Paste | 未开放；CopyAsync 只有文本写入这一小项相似能力 |
| `IWeatherLease` | weather.Lease → 天气视图 | 选择 key、最新天气、过期状态 | Dispose 释放数据需求租约 | 未开放 |
| `IWeatherViewHost` | weather.WeatherPanelHost → 天气页面/设置 | 核心控件、Offline、天气偏好、城市列表、选中索引 | 修改城市/偏好/索引、Save、OpenSettings，内部转调核心服务 | 未开放；是插件适配器 |
| `IWeatherPage` | weather.WeatherView → 天气页面容器 | Element | Render、Cancel、Show、ReloadSettings | 未开放 |
| `IWeatherDesktop` | weather → 天气视图/设置/集成 | 城市面板、数据租约、预览、定位来源、缓存快照、服务状态、探测/搜索/解析/定位/读天气 | Bind、创建页面/徽标、Wake、设置定位结果、保存/释放缓存、使来源失效 | 未开放；定位和天气查询都不是核心 SDK 服务 |

## 插件实现、供核心或其他插件调用的扩展接口：39 个契约

这类契约是“插件把实现交给调用者”，不是“插件向核心请求这项服务”。其中多数由核心回调；图标、通知页面附加项等也由其他官方插件查询。接口声明均不直接向第三方 SDK 开放；只有表中明确列出的回调/声明式替代能力可用。

| 契约 | 调用方向 / 读取或回调 | 能修改 / 影响 | SDK v1 对应能力 |
|---|---|---|---|
| `IOfficialPlugin` | 核心 → 插件 Activate(context) | 建立激活、注册资源与贡献；外部包由核心 ExternalPluginSession 适配 | 部分对应 PluginBase.InitializeAsync / StopAsync，不开放 IPluginContext 对象 |
| `IPluginViews` | 核心 → 插件 VisibilityChanged(view) | 插件据窗口/profile/可见性调整内部采集需求 | 部分对应 PageAsync 的 visible/hidden；没有同样的宿主窗口/profile 契约 |
| `IPluginCommands` | 核心 → 插件 ExecuteAsync(id,args,cancellation) | 执行插件命令，返回结果；外部包由 ExternalPluginSession 转发 | 部分对应 PluginBase.ExecuteAsync，本包 command/hotkey 贡献 |
| `IPluginBackupCollections` | 核心备份流程 → usage 等提供者 ExportRows/ImportRows | 读取导出业务行；按键导入/替换业务行 | 未开放 |
| `IPluginImportNotes` | 核心 → 插件 AfterImport(BackupPackage,DeckSettings) | 检查导入并返回提示；接收设置对象，不应误认为类型强制只读 | 未开放 |
| `ICompactVisibility` | 核心 → 插件 IsVisible(id,settings,style) | 决定本贡献紧凑区有效可见性 | 未开放该判断回调；基本 compact 声明可用 |
| `IDesktopSettingsValidator` | 核心 → 插件 Validate(DeckSettings) | 校验/规范化完整可变宿主设置 | 未开放 |
| `IDesktopBinding` | 核心 → 插件 Attach(platform)、Changed(change) | 取得核心服务、响应设置/显示器/包/恢复事件，重绑内部业务 | 未开放该对象和 Changed；InitializeAsync 仅承担公开激活入口 |
| `IDesktopViewFactory` | 核心 → 插件 CreateView(id,request) | 返回任意进程内 WPF 业务/设置/工具栏视图 | 部分对应声明式 page/settings/compact；不能返回任意 WPF |
| `IDesktopToolbarContent` | 核心 → 插件 HasToolbarContent(id,slot) | 决定共享工具栏中是否放入本包视图 | 未开放 |
| `IDesktopToolbarState` | 核心读取插件 HideClock | 插件临时占用共享时钟位置 | 未开放 |
| `IDesktopPageInteraction` | 核心 → 插件 Opened/Holds/Escape/PressedAt/Released/Flush/Closed | 管理编辑、保持页面、优先消费 Escape、刷新/结束内部输入 | 未开放此保持/Escape 契约；普通页面事件不等价 |
| `IDesktopSurfaceBackdrop` | 核心读取插件 SurfaceBackdrop | 插件提供跨整个面板的背景装饰 | 未开放 |
| `IDesktopNativeWheel` | 核心 → 插件 Wheel | 消费原生横/纵滚轮、取消内部手势 | 未开放 |
| `IDesktopPageLayout` | 核心 → 插件 ArrangePage | 插件按实际尺寸调整内部 WPF 布局 | 未开放尺寸回调；SDK 布局由声明与宿主决定 |
| `IDesktopViewState` | 核心 → 插件 Capture/RestoreViewState | 重建时捕获/还原插件不透明 UI 状态 | 未开放；SDK 自己保存页面模型，不传任意宿主对象 |
| `IDesktopPagePresentation` | 核心 → 插件 DescribePage | 声明页面尺寸/范围、标题区域、导航图标等 | 未开放这组尺寸/导航外观元数据 |
| `IDesktopSettingsPlacement` | 核心 → 插件 SettingsPlacements | 把本包设置表单放入指定现有页/分组/顺序 | 未开放；第三方 settings 独立进入设置导航 |
| `IDesktopSettingsPages` | 核心 → 插件 SettingsPages | 把一个设置贡献细分为子页、别名、分组、导航显示 | 部分对应基础 settings 贡献；没有同样的子页/别名/placement API |
| `IDesktopSettingsSearch` | 核心 → 插件 SettingsSearchItems | 提供搜索条目、关键字和深链目标 | 未开放自定义搜索提供者 |
| `IDesktopSettingsReset` | 核心 → 插件 CanReset/ResetWarning/ResetSettings | 返回重置能力/警告，重置本包负责的字段 | 未开放该标准回调；作者可在自己设置页实现按钮 |
| `IDesktopCompactSettings` | 核心 → 插件 OwnsVisibility/Help | 声明由本包负责紧凑可见性配置及帮助 | 未开放 |
| `IDesktopIndicatorVisibility` | 核心 → 插件 IsIndicatorVisible | 决定指示条贡献可见性 | 未开放，公开 SDK 无 indicator 贡献 |
| `IDesktopCompactView` | 核心 → 插件读取度量、Fit/Arrange 行列；插件发度量变化事件 | 本包紧凑视图宽高/适配/列布局 | 未开放度量和 WPF 适配回调；仅基础 compact 声明可用 |
| `IDesktopCompactLeadingView` | 核心读取插件 LeadingCompactView/Metrics | 在紧凑布局前部提供独立固定内容 | 未开放 |
| `IDesktopSettingsNavigation` | 核心 → 插件 NavigateSettingsControl | 跳转插件内部控件/子视图/对话框 | 未开放该深链回调 |
| `IDesktopPageNavigation` | 核心读取图标/名称并回调 PressNavigation | 插件控制导航外观及重复点击动作 | 未开放 |
| `IDesktopDropContribution` | 核心 → 插件 AcceptsExternalFiles/AcceptsDrop | 判断本包哪个页面接收原生拖放对象 | 未开放 |
| `IDesktopPageDrop` | 核心 → 插件 EnterDrop/LeaveDrop/CompleteDrop | 管理拖入状态、接收和处理原生数据对象 | 未开放 |
| `IDesktopSettingsNavigationSection` | 核心 → 插件 SettingsNavigationSection | 声明设置侧栏分组，允许多个包参与同组 | 未开放自定义分组提供者 |
| `IDesktopIconSource` | 核心/官方业务消费者 → Agent 等插件 Handles/GetIcon；插件发 IconLoaded | 解析包拥有的图标引用并更新显示 | 未开放 |
| `IDesktopPromptVisual` | 核心提示流程 → notices/music 等插件 Show/Withdraw/Dispose | 展示/撤回/销毁插件自己的提示视觉 | 未开放 |
| `IDesktopPromptReceiver` | 核心 → notices.ReceivePrompt | 把普通核心提示交给通知插件展示 | 未开放 |
| `IDesktopCommandState` | 核心托盘 → notices 等提供者 CanExecute/Label | 改变贡献命令的可用性/动态文字 | 未开放，公开 SDK 无 tray-command 贡献 |
| `IDesktopCompactAttention` | 核心 → notices.IncludesAgents | 决定紧凑通知区是否计入 Agent 注意项 | 未开放 |
| `IDesktopNoticeMarkSource` | 通知展示消费者 → devices/usage 等插件 CreateNoticeMark | 插件提供自己发出通知的标记视觉 | 未开放 |
| `IDesktopNoticePageAddons` | notices → agenda 等插件 CreateNoticePageAddon | 为通知页创建业务包附加视图 | 未开放 |
| `IDesktopNoticePageAddon` | notices → agenda 附加项，读取归属/视图并回调焦点、Escape、关闭 | 编辑通知关联业务、提供条带/编辑器/动作/行标记，保持内部编辑状态 | 未开放 |
| `INoticeMessageHandler` | 核心通知管道路由 → agent/notices 等插件 Routes/HandleAsync | 处理通知协议请求，返回回复及可等待结果 | 未开放；第三方 SDK 的专用管道不是此通知业务路由 |

## 不在上述 80 个内、但经返回值触达的 5 个 Core 接口

接口文件位于 Core 也不决定提供方：下面只有凭据 facade 是核心服务，其余是插件业务/扩展。

| 契约 | 当前提供方 → 调用方 | 调用及修改范围 | SDK v1 |
|---|---|---|---|
| `IProviderSecrets` | 核心 PackageCredentials / ProviderSecrets → 官方插件 | Read/Write/Delete 凭据；按官方清单的 CredentialIds/CredentialCollection 做逻辑归属过滤 | 部分对应 Read/WriteCredentialAsync：第三方本包字符串 key、DPAPI CurrentUser；不开放 Guid/其他包凭据 |
| `IThemePreferencesProvider` | clock/usage 等插件 → 核心 | 返回该插件的 ThemePreferences | 未开放 |
| `IThemePreferences` | clock/usage 等插件 → 核心主题流程 | Capture/Restore/Match/RestoreShared/PaletteChanged；读取或修改传入 DeckSettings/主题选择 | 未开放 |
| `IAgendaBook` | agenda.Storage.AgendaBook → 日程/通知集成 | 读列表/快照、Load/Import/合并、增删改日程/待办/每日笔记、提醒进度、通知关联条目等 | 未开放；日程数据实现属于 agenda |
| `INoticeInbox` | notices.Engine.NoticeHub → 通知/其他集成 | 读取通知集合/查找通知、MarkViewed 标记已查看 | 未开放；通知列表实现属于 notices |

凭据边界补充：PackageCredentials 对新账户的首次 Write 有一条例外：本包声明了 CredentialCollection、目标 Guid 尚未被其他包占有且当前没有已有秘密时，允许先写凭据再提交账户设置行。这是官方进程内 facade 的逻辑，不是第三方字符串 key API 的跨包权限。

## record 中的服务回调同样需要按提供方区分

这些数据契约已包含在 [完整源码声明](contracts-api-reference.md)；含 Func/Action 的 record 也能携带操作能力。以下均没有作为原对象向第三方 SDK 开放。

| 契约 | 当前来源与用途 | 携带的调用 / 修改能力 |
|---|---|---|
| `DesktopViewRequest` | 核心 RegistrationViews 创建，传给官方插件视图 | 外观/本包选项、方案、设置控件；展示拥有者对话框、读键盘/指针状态、取得焦点、开始/结束输入、读收起边界、关闭面板、刷新/显示工具栏菜单 |
| `DesktopPrompt` / `DesktopPromptAction` | 核心或官方插件构造，交给提示展示流程 | 动作 Invoke、Dismiss、按设置判断可见性、Presentation 工厂；动作执行能力由构造者决定 |
| `DesktopNoticePageAddonRequest` | notices 构造，传给 agenda 等附加项 | 查找通知时间点、通知视图刷新、聚焦编辑器/结束编辑、判断代码、Dismiss 通知 |
| `AgendaEnvironment` | 日程适配代码构造，传给 agenda 业务数据 | 设置读取、通知权限、Post/Delete 通知、面板展示及视图宿主工厂 |
| `AgentEnvironment` | Agent 适配代码构造，传给会话服务 | 数据目录、历史保留配置、会话开始通知、关闭 Ask |
| `ClipboardSyncEnvironment` | sync 适配代码构造，传给同步服务 | 设置/目录/Dispatcher、ShelfWorkspace、剪贴板序号、核心对话框服务 |
| `MailEnvironment` | mail 适配代码构造，传给邮箱连接服务 | 账户/通知权限、Post、读写凭据、日志、打开 URL、忘记账户 |
| `MusicEnvironment` | music 适配代码构造，传给媒体服务 | Dispatcher、数据目录、设置读取；设置返回值是可变对象 |
| `ReadingsEnvironment` | monitor/devices 适配代码构造，传给采集服务 | 按方案取得设置、通知、采用设备选择 |
| `ShelfEnvironment` | shelf 适配代码构造，传给中转站服务 | 设置/退出状态、平台工厂、进程识别、文件分享服务、创建剪贴板监听及内容回调 |
| `WeatherEnvironment` | weather 适配代码构造，传给天气服务 | 城市/偏好/内存/显示/后台状态、Post、数据目录、视图宿主工厂 |
| `NoticesEnvironment` | notices 适配代码构造，传给通知服务 | 设置、Present/Withdraw、日志、Windows toast/本地图标读取、Agent 服务、Shell 打开 |

## 第三方 SDK 已开放的完整调用面

以下是第三方可调用的稳定入口；其功能都由宿主适配执行。没有开放上面 80 个接口对象，也没有跨包 Provider 调用。

| API | 可读 / 可写范围 | 未包含的能力 |
|---|---|---|
| `ReadSettingsAsync` | 读取本包全局 JSON 快照 | 宿主全量设置、别包设置、宿主 profile 设置 |
| `WriteSettingsAsync` | 替换本包全局 JSON，作者需自己合并并发修改 | 任意宿主字段、别包配置、按字段事务补丁 |
| `ReadCredentialAsync` | 本包 key 的凭据 | 别包凭据、官方 Guid 凭据接口 |
| `WriteCredentialAsync` | 写入/清除本包 key 凭据 | 创建宿主级权限或修改其他包秘密 |
| `LogAsync` | 诊断 category 与 diagnosticId | 任意异常正文/自由文本日志接口 |
| `ShowPageAsync` | 打开本包 page，可指定焦点控件 | 别包页面、任意设置路由、通知提示 surface |
| `TogglePageAsync` | 打开或收起本包 page | 任意窗口/其他包导航控制 |
| `CopyAsync` | 写系统剪贴板文本 | 读取/监听剪贴板、多格式 DataObject、模拟粘贴、文件分享 |
| `UpdateAsync` | 本页面实例的控件 Value/Append/Enabled，按 generation/sequence 更新 | 任意 WPF、宿主布局/外观对象、其他包页面 |

插件提供给宿主的公开回调为 `PluginBase.InitializeAsync`、`ExecuteAsync`、`PageAsync`、`StopAsync`；通过 `PluginProcess.RunAsync` 接入。可声明的贡献是 page/compact/settings/command/hotkey，控件是 columns/group/input/output/select/button/status。按钮、编辑、选择、焦点、显示/隐藏及快照通过 PageAsync 传入。完整参数和协议/打包辅助 API 见 [SDK v1 文档](v1.md)。

## 核心交互规则与内容滚动的边界

`MouseWheelAction` 和 `DeckSettings.MouseWheel` 属于核心设置：None、Pages、Volume；展开面板由 `RegisteredPanelWindow.PanelWheel` 执行默认动作。设置页现有帮助文案明确：仅在展开面板区域生效，歌词、明细等会滚动的内容区不受该默认动作影响。因此它不是“任何位置的滚轮都必须翻页”的绝对规则。

第三方页面中的 TextBox、ComboBox、外层 ScrollViewer 都由核心的 `ExternalPluginPage` 根据声明创建。当前翻译页的外层滚动消费来自这个宿主渲染器，不是 Hy-MT2 通过 SDK 修改了全局 MouseWheel 设置。第三方没有独立的滚轮回调/拦截契约，也不能通过本包 WriteSettingsAsync 修改该核心字段。官方进程内页面则能实现 IDesktopNativeWheel 或自己的内容滚动处理。

用户在确认现有内容滚动例外后要求保留现状，本次不修改滚轮实现，也不改变这些例外。交互规则的定义与第三方渲染器行为属于核心维护范围；插件自己的翻译、网络和 OCR 业务仍由插件维护。

## 权限结论

开放接口与操作系统权限要分开理解：第三方通过上述 RPC 访问的设置、凭据和页面按包限定，但第三方 exe 仍以当前 Windows 用户运行，未启用文件/网络/原生 API 沙箱；官方插件则在宿主进程内完全信任。插件自行联网、截图 OCR、使用文件或剪贴板不是这些未开放宿主接口已被授权的证明。

本次仅澄清和补全契约归属文档，没有扩展 SDK 权限，也没有把官方业务接口迁回核心。
