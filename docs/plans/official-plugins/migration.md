# 配置迁移与作用域

基线文件来自 `30900738`。宿主首次读取未标记的旧配置时先运行既有字段升级，再在同一目录用原子替换写入格式 1，原始字节保存在 `settings.before-plugins-<编号>.json`。再次启动读取 `SettingsFormat`。备份导入也经过 `SettingsMigrations.Read`，导入前的恢复包继续由原流程创建。未知格式会中止加载。

## 数据路径

全局字段保存在根对象的 `PluginGlobals[插件 ID]`，由所有方案共享。每个方案的 `Values.PluginValues[插件 ID]` 保存本方案字段；根对象的 `PluginValues` 是当前方案投影。缺包时照常读写 JSON。启停状态单独保存在根对象 `DisabledPlugins`，空列表表示默认启用全部官方包。停用插件保留其页面开关、后台设置和布局。

格式 1 直接读写每个插件的 JSON 对象。新建配置在空宿主中复制、校验和保存，插件区仍为空。已启用的插件在加载和更新设置时校验自己的选项。遇到更高版本的插件 `$format`，旧版本的类型化选项使用临时默认值，保存时保留原对象。导出给旧版本的兼容快照时，非当前方案也会还原旧字段名。

| 插件 ID | 全局旧字段 | 方案旧字段 |
|---|---|---|
| `brimdeck.clock` | — | `NotchClock`、`CapsuleClock`、`ClockStyle`、`ClockColor`、`ClockCustomColor`、`ClockGradient`、`Clock24Hour`、`ClockSeconds`、`ClockDate`、`ClockDatePosition`、`ClockDateFormat`、`ClockWeekday` |
| `brimdeck.weather` | `Weather`、`WeatherCities`、`WeatherSelected` | `WeatherLayout`、`NotchWeather`、`CapsuleWeather` |
| `brimdeck.usage` | `UsageAutoSync`、`IncludeWsl`、`Apps`、`RefreshHotkey` | `NotchSummary`、`CapsuleSummary`、`QuotaRingLetters`、`QuotaRingStyle`、`QuotaRingRemaining`、`QuotaAlerts`、`QuickSize` |
| `brimdeck.music` | `NeteaseFullControlEntry`、`NeteaseAutoFullControl`、`NeteaseFullControl`、`KugouFullControl`、`AppleMusicFullControl`、`IgnoredMediaApps` | `NotchMusic`、`CapsuleMusic`、`NotchEqualizer`、`CapsuleEqualizer`、`EqualizerAlways`、`EqualizerBars`、`EqualizerColor`、`EqualizerCustomColor`、`EqualizerMode`、`MusicText`、`MusicTrackNotice`、`MusicTrackNoticeInPart`、`MusicInstrumentalTitle`、`MusicLyricAutoWidth`、`MusicTitleAutoWidth`、`MusicPausedHide`、`MusicCompactCover`、`MusicPageCover`、`MusicIndicatorProgress`、`LyricsEnabled`、`MusicSimulatedKaraoke`、`MusicLyricsLayout`、`MusicLyricsAlign`、`MusicCaptionOrder`、`MusicCompactBackdrop`、`MusicBackdrop`、`MusicDragLeft`、`MusicDragRight`、`MusicDragUp`、`MusicDragDown`、`MusicSwipeLeft`、`MusicSwipeRight`、`MusicEqualizerBars`、`MusicLyricColor`、`MusicLyricCustomColor` |
| `brimdeck.monitor` | `MonitorInterval`、`MonitorTrafficPeriod`、`MonitorGpu`、`MonitorGpuName`、`MonitorGpuUsage` | `NotchMonitor`、`CapsuleMonitor`、`MonitorPalette`、`MonitorCustomColors`、`CompactWarningColor`、`CompactCriticalColor`、`CompactSmoothing`、`CoreDisplay`、`CoreMatrixColumns`、`ExpandedLayoutGrid`、`ExpandedCustomCards`、`ExpandedCardOrder`、`ExpandedReadings`、`MonitorShowFree`、`MonitorProcesses`、`MonitorSort`、`MonitorMain`、`MonitorTemperatures`、`MonitorStorage`、`MonitorPower`、`MonitorFrames`、`CompactMonitor`、`CompactMonitorItems`、`CompactReadings` |
| `brimdeck.shelf` | `ClipboardRecord`、`ClipboardClickCopyOnly`、`ClipboardExcluded`、`ClipboardKeepHistory`、`ClipboardKeepFor`、`TransferDragOut`、`TransferRemoveAfterCopyDrop` | `NotchTransfer`、`CapsuleTransfer`、`ShelfShown`、`ShelfArrangement`、`ShelfSameSideStack`、`ShelfFileShare`、`ShelfStripWheelSwitch`、`ShelfMiddleSwitch`、`ShelfSwipeSwitch`、`ShelfClipView`、`ShelfFileView` |
| `brimdeck.devices` | `DeviceChoices` | `NotchDevices`、`CapsuleDevices`、`DeviceFigures`、`DeviceLowPercent`、`DeviceWarningPercent`、`DeviceBatteryEstimates`、`DeviceConnectNotice`、`DeviceBatteryNotice` |
| `brimdeck.notices` | `NoticeWslDistros`、`NoticeCommandAccess`、`NoticeStyles`、`NoticeStaySeconds`、`NoticeSoundVolume`、`NoticeStripIcons`、`NoticeHoverStays`、`NoticeCodeCopy`、`NoticeCodes`、`NoticeRespectFocus`、`NoticesPausedUntil`、`NoticeHistory`、`NoticeHistoryHours`、`NoticeHotkey`、`NoticeApps`、`NoticeAppsListed`、`NoticeClockUnlisted` | `NotchNotices`、`CapsuleNotices`、`NoticeIsland` |
| `brimdeck.agent` | `NoticeStripAgents`、`NoticeAgentsMerged`、`AgentHarnessesFound`、`AgentApprovalsHeld`、`AgentQuestionsHeld`、`AgentHarnessesSeen`、`AgentStyles`、`AgentStyleOf` | — |
| `brimdeck.agenda` | `AgendaStripMode`、`AgendaStripEvents`、`AgendaStripTodos`、`AgendaStripNote`、`AgendaStripEventForm`、`AgendaStripTodoForm`、`AgendaWeekStart`、`AgendaEventMinutes`、`AgendaRemindTimed`、`AgendaRemindAllDay`、`AgendaSnoozeMinutes`、`AgendaLeftTodos`、`AgendaDoneTodos`、`AgendaFromNotices` | `AgendaView`、`AgendaBlocks`、`NotchAgenda`、`CapsuleAgenda` |
| `brimdeck.mail` | `MailAccounts` | — |
| `brimdeck.sync` | — | `WeTypeClipboardSync`、`DoubaoClipboardSync`、`LanClipboardSync` |

表中每个旧字段在对应插件对象内沿用原字段名、JSON 类型和枚举值。天气的 `Weather` 对象整体复制，保留数据源、单位、预警、位置及收起样式。用量的 `Apps` 数组保留来源实例 ID 和凭据引用。密钥与账户登录仍遵守原备份选项。宿主主题选择、每主题的配色覆盖、显示器绑定、方案规则和按位置触发的页面快捷键均沿用原字段。

## 页面和收起布局

下列字段均属于方案。表中三组旧字段依次映射到对应插件的 `page.visible`、`page.width`、`page.height`，页面的稳定 ID 由插件 ID 加 `.page` 构成。

| 插件 ID | 旧可见性 | 旧宽度 | 旧高度 |
|---|---|---|---|
| `brimdeck.usage` | `UsagePage` | `Width` | `Height` |
| `brimdeck.music` | `MusicPage` | `MusicWidth` | `MusicHeight` |
| `brimdeck.monitor` | `MonitorPage` | `MonitorWidth` | `MonitorHeight` |
| `brimdeck.shelf` | `ClipboardPage` | `ClipboardWidth` | `ClipboardHeight` |
| `brimdeck.devices` | `DevicesPage` | `DevicesWidth` | `DevicesHeight` |
| `brimdeck.weather` | `WeatherPage` | `WeatherWidth` | `WeatherHeight` |
| `brimdeck.notices` | `NoticesPage` | `NoticesWidth` | `NoticesHeight` |
| `brimdeck.agenda` | `AgendaPage` | `AgendaWidth` | `AgendaHeight` |

`PageOrder`、`NotchOrder`、`CapsuleOrder`、`DefaultPage`、`LastPage` 移入 `ContributionLayout` 并使用稳定 ID。`DefaultPage.Last` 保存为 `last`，`DefaultPage.Hover` 保存为 `hover`。收起枚举的映射如下。

| 旧枚举 | 贡献 ID |
|---|---|
| `Rings` | `brimdeck.usage.compact` |
| `Music` | `brimdeck.music.compact` |
| `Equalizer` | `brimdeck.music.equalizer` |
| `Monitor` | `brimdeck.monitor.compact` |
| `Transfer` | `brimdeck.shelf.compact` |
| `Devices` | `brimdeck.devices.compact` |
| `Weather` | `brimdeck.weather.compact` |
| `Clock` | `brimdeck.clock.compact` |
| `Notices` | `brimdeck.notices.compact` |
| `Agents` | `brimdeck.agent.compact` |
| `Agenda` | `brimdeck.agenda.compact` |

旧版归一化会把单列的 Agents 合并到 Notices 位置。新插件或临时缺席的贡献所占的位置和默认页 ID 随配置保留。
