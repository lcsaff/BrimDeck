# 上游 dev 合并核对 · 2026-12-03

原分支 `codex/official-plugins-plan@3ae9617cf9135017452c827dd8cfdb759a87c6d9`，目标 `6b1be599e3efeebb5e118776fc222e85acba9e93`，共同基点 `30900738e2bc9a5a82d1f05cea3e8ceb7a0bf38e`。在独立工作树 `codex/merge-upstream-dev` 中以真正的双亲合并提交落地；上游变更 143 个文件，实际 Git 冲突 40 个。

## 归属与合并决定

- 监控继续由 monitor 持有采样。保留本地每代线程自己的磁盘查询及异步停止，接入物理盘读写速度、活动比例、驱动器盒和按需温度门控。旧平铺配置、插件配置及非当前方案均转换；已有 Gauge 的用户选择保留。
- CompactText 与中线度量放在 DesktopContracts。保留旧 Draw 签名，并增加可记录真实拥有者的绘制入口。时钟、音乐、监控、设备、天气、日程、通知、Agent 和文件计数都测真实包控件；usage 字母环也纳入。滚动标题采用一致的 AwayFromZero 中线舍入。
- Agent 首次工作前延后启动提示，按轮次显示真实指令并去重。通知页列出所有保留日期，首屏 30 行，继续滚动增加；重开时重新建立未读集合并限制普通保留选择，明确打开的深层通知可展开到其行。
- 音乐接入高对比歌词颜色、跨歌词行即时刷新、完整控制按钮底部空间及清晰的切页截图。宿主适配层将背景转场透明度与 SurfaceTransparency 相乘，Line 样式继续由宿主抑制。
- 天气省区搜索保留现行页面注册，降水分级与小时图改动进入天气服务/视图。中转站侧栏与文件双击、用量页布局及会话匹配已提前移植，经对照保留现行实现。
- TRAE 与钉钉按页读取加密数据库/WAL。TRAE 使用独立 VFS 名称并在每次查询关闭连接后注销、释放原生回调表，适应插件热卸载。读取回归使用合成数据，不访问真实账号。
- 更新器保留当前发行包和恢复协议，接入续传、重试、校验及写入错误处理。CI 保留插件边界、SDK、公共程序集消费者和宿主导航检查，并加入像素及插件专项回归。
- 未把新的 CompactText、DiskActivityReader、TraeSqliteFiles 或已删除的 AgentCenter 放回宿主编译。自动合并的旧展示文件按下表复核其现行入口。

## 验证记录

使用 `%LOCALAPPDATA%/BrimDeckToolchains/dotnet-10.0.404`，进程 PATH、DOTNET_ROOT 和 DOTNET_ROOT_X64 一致。原工作目录的未提交改动不参与独立工作树构建。

| 检查 | 结果 |
| --- | --- |
| Release 解决方案 | 最终通过，0 错误、0 警告（增量构建） |
| 核心 | 7,858 项通过；磁盘迁移专项 106 项通过 |
| Windows hosted | 321 项通过，含新增按需采样专项 6 项 |
| 原生媒体 | 91 项通过 |
| 插件源码边界 | 30 个工程通过，仅保留既有 2 条日程界面源例外 |
| 第三方平台 | 75 项通过 |
| 第三方真实 WPF 页面 | 独立 SDK 模板生成的包通过 20 项 |
| SDK 独立发行 | NuGet、独立打包器、验收驱动、仓库外模板及 .brimplugin 生成全部通过 |
| 公共程序集消费者 | 仓库外 counter 工程构建通过，0 错误、0 警告 |
| Agent 指令/钉钉 | 9 项通过 |
| 音乐绘制 | 8 项通过 |
| TRAE 原生加密查询 | 6 项通过，包括成功、失败、重查及缓存后的 VFS 注销 |
| 真实宿主导航/组合 | 9 项通过 |
| 收起栏像素 | 26,960 个组件、93,640 段文字，0 失败；普通文字最差 0.09px，Pixel 时钟按原有 0.50px 例外通过。保留 0.1px/0.01px 阈值，修复矩阵暴露的 70 处滚动文字偏移 |
| 通知历史及富文本焦点 | 17 项通过，含实际 Window Loaded 前后保留 Agent 会话选择；分页及过滤使用真实插件页与 Hub |

日志、SDK 输出与 8 组像素检查图归档于原工作目录 `.artifacts/upstream-dev-merge-6b1be599`。硬件专属完整 Windows 测试、真实第三方账号、双物理显示器及独立安装/卸载不由上述托管与隔离夹具结果代表。

## 143 项逐文件映射

“现行入口”指实际承接行为的源文件；旧宿主文件继续作为历史/工具适配器存在时，不以其文本合并代替生产行为移植。

| 上游文件 | 现行入口或核对范围 |
| --- | --- |
| `.github/workflows/ci.yml` | `.github/workflows/ci.yml` |
| `docs/en-US/agents.md` | `docs/en-US/agents.md` |
| `docs/en-US/clipboard.md` | `docs/en-US/clipboard.md` |
| `docs/en-US/devices.md` | `docs/en-US/devices.md` |
| `docs/en-US/notices.md` | `docs/en-US/notices.md` |
| `docs/en-US/privacy.md` | `docs/en-US/privacy.md` |
| `docs/en-US/system-monitor.md` | `docs/en-US/system-monitor.md` |
| `docs/en-US/weather.md` | `docs/en-US/weather.md` |
| `docs/zh-CN/agents.md` | `docs/zh-CN/agents.md` |
| `docs/zh-CN/clipboard.md` | `docs/zh-CN/clipboard.md` |
| `docs/zh-CN/devices.md` | `docs/zh-CN/devices.md` |
| `docs/zh-CN/notices.md` | `docs/zh-CN/notices.md` |
| `docs/zh-CN/privacy.md` | `docs/zh-CN/privacy.md` |
| `docs/zh-CN/system-monitor.md` | `docs/zh-CN/system-monitor.md` |
| `docs/zh-CN/weather.md` | `docs/zh-CN/weather.md` |
| `releases/1.4.0-alpha.3.md` | `releases/1.4.0-alpha.3.md` |
| `scripts/readme-media/AddCityScene.cs` | `scripts/readme-media/AddCityScene.cs` |
| `scripts/readme-media/DrivesScene.cs` | `scripts/readme-media/DrivesScene.cs` |
| `scripts/readme-media/Program.cs` | `scripts/readme-media/Program.cs` |
| `scripts/readme-media/WeatherScene.cs` | `scripts/readme-media/WeatherScene.cs` |
| `src/BrimDeck.Core/Agents/AgentSessions.cs` | `plugins/brimdeck.agent/Sessions/AgentSessions.cs` |
| `src/BrimDeck.Core/Agents/AgentStacks.cs` | `plugins/brimdeck.agent/Sessions/AgentStacks.cs` |
| `src/BrimDeck.Core/Agents/AgentStyles.cs` | `src/BrimDeck.Core/Agents/AgentStyles.cs` |
| `src/BrimDeck.Core/AppUpdates.cs` | `src/BrimDeck.Core/AppUpdates.cs` |
| `src/BrimDeck.Core/CompactMonitor.cs` | `src/BrimDeck.Core/CompactReadingOptions.cs; plugins/brimdeck.monitor/Model/CompactMonitor.cs` |
| `src/BrimDeck.Core/CompactSources.cs` | `plugins/brimdeck.monitor/Model/CompactSources.cs` |
| `src/BrimDeck.Core/CoreMatrix.cs` | `plugins/brimdeck.monitor/Model/CoreMatrix.cs` |
| `src/BrimDeck.Core/DeviceProtocols.cs` | `plugins/brimdeck.devices/Model/DeviceProtocols.cs` |
| `src/BrimDeck.Core/EqualizerLayout.cs` | `plugins/brimdeck.music/Model/EqualizerLayout.cs` |
| `src/BrimDeck.Core/ExpandedGrid.cs` | `plugins/brimdeck.monitor/Model/ExpandedGrid.cs` |
| `src/BrimDeck.Core/InstallerUpdates.cs` | `src/BrimDeck.Core/InstallerUpdates.cs` |
| `src/BrimDeck.Core/MediaAppTarget.cs` | `plugins/brimdeck.music/Model/MediaAppTarget.cs` |
| `src/BrimDeck.Core/MonitorFormat.cs` | `plugins/brimdeck.monitor/Model/MonitorFormat.cs` |
| `src/BrimDeck.Core/MusicLayout.cs` | `plugins/brimdeck.music/Model/MusicLayout.cs` |
| `src/BrimDeck.Core/Notices/DingTalkStore.cs` | `plugins/brimdeck.notices/Native/DingTalkStore.cs` |
| `src/BrimDeck.Core/Notices/NoticePageFocus.cs` | `plugins/brimdeck.notices/Engine/NoticePageFocus.cs` |
| `src/BrimDeck.Core/PlaceSearch.cs` | `plugins/brimdeck.weather/Services/PlaceSearch.cs` |
| `src/BrimDeck.Core/Pricing.cs` | `plugins/brimdeck.usage/Readers/Pricing.cs` |
| `src/BrimDeck.Core/RainLevels.cs` | `plugins/brimdeck.weather/Services/RainLevels.cs` |
| `src/BrimDeck.Core/ScriptProvider.cs` | `plugins/brimdeck.usage/Readers/ScriptProvider.cs` |
| `src/BrimDeck.Core/SettingsMigrations.cs` | `src/BrimDeck.Core/SettingsMigrations.cs` |
| `src/BrimDeck.Core/Shelf.cs` | `plugins/brimdeck.shelf/Storage/Shelf.cs` |
| `src/BrimDeck.Core/Storage.cs` | `plugins/brimdeck.monitor/Model/Storage.cs` |
| `src/BrimDeck.Core/StripPresence.cs` | `plugins/brimdeck.monitor/Model/StripPresence.cs` |
| `src/BrimDeck.Core/TraeUsage.cs` | `plugins/brimdeck.usage/Readers/TraeUsage.cs` |
| `src/BrimDeck.Core/UsageService.cs` | `plugins/brimdeck.usage/Readers/UsageService.cs` |
| `src/BrimDeck.Core/WeatherHourHistory.cs` | `plugins/brimdeck.weather/Services/WeatherHourHistory.cs` |
| `src/BrimDeck.Core/WeatherSources.Aggregator.cs` | `plugins/brimdeck.weather/Services/WeatherSources.Aggregator.cs` |
| `src/BrimDeck.Core/WeatherSummary.cs` | `plugins/brimdeck.weather/Services/WeatherSummary.cs` |
| `src/BrimDeck/AgendaStripView.cs` | `plugins/brimdeck.agenda/AgendaStripView.cs` |
| `src/BrimDeck/AgentCenter.cs` | `plugins/brimdeck.agent/AgentPlugin.cs` |
| `src/BrimDeck/App.xaml.cs` | `src/BrimDeck/App.xaml.cs; plugins/brimdeck.monitor/MonitorPlugin.cs` |
| `src/BrimDeck/ClockFace.cs` | `plugins/brimdeck.clock/ClockFace.cs` |
| `src/BrimDeck/CompactLine.cs` | `src/BrimDeck.DesktopContracts/CompactLineMetrics.cs; CompactWords.cs` |
| `src/BrimDeck/CompactStacks.cs` | `plugins/brimdeck.notices/NoticeCompactStacks.cs; plugins/brimdeck.shelf/ShelfCompactBadge.cs` |
| `src/BrimDeck/CompactText.cs` | `src/BrimDeck.DesktopContracts/CompactText.cs; CompactWords.cs` |
| `src/BrimDeck/DeviceStrip.cs` | `plugins/brimdeck.devices/Views/DeviceStrip.cs` |
| `src/BrimDeck/IslandNotice.Marks.cs` | `plugins/brimdeck.notices/IslandNotice.Marks.cs` |
| `src/BrimDeck/IslandNotice.cs` | `plugins/brimdeck.notices/IslandNoticeWindow.cs` |
| `src/BrimDeck/MainWindow.AgentStrip.cs` | `plugins/brimdeck.notices/NoticesPlugin.Compact.cs; plugins/brimdeck.agent/AgentViews.cs` |
| `src/BrimDeck/MainWindow.CompactAttention.cs` | `plugins/brimdeck.notices/NoticesPlugin.Compact.cs` |
| `src/BrimDeck/MainWindow.CompactColumn.cs` | `src/BrimDeck/RegisteredPanelWindow.Compact.cs; per-plugin compact views` |
| `src/BrimDeck/MainWindow.Music.cs` | `plugins/brimdeck.music/MusicPageView.cs; MusicPageLayout.cs; MusicViews.CompactTitle.cs` |
| `src/BrimDeck/MainWindow.MusicWash.cs` | `plugins/brimdeck.music/MusicPageBackdrop.cs; src/BrimDeck/RegisteredPanelWindow.Presentation.cs` |
| `src/BrimDeck/MainWindow.NoticeFilter.cs` | `plugins/brimdeck.notices/NoticesPlugin.Compact.cs` |
| `src/BrimDeck/MainWindow.NoticeStrip.cs` | `plugins/brimdeck.notices/NoticesPlugin.Compact.cs` |
| `src/BrimDeck/MainWindow.Notices.cs` | `plugins/brimdeck.notices/NoticePageView.cs; NoticePageView.History.cs` |
| `src/BrimDeck/MainWindow.Shelf.cs` | `plugins/brimdeck.shelf/Views/ShelfPage.Shelf.cs` |
| `src/BrimDeck/MainWindow.ShelfArrange.cs` | `plugins/brimdeck.shelf/Views/ShelfPage.ShelfArrange.cs` |
| `src/BrimDeck/MainWindow.ShelfViews.cs` | `plugins/brimdeck.shelf/Views/ShelfPage.ShelfViews.cs` |
| `src/BrimDeck/MainWindow.ThemeFade.cs` | `plugins/brimdeck.music/MusicPageBackdrop.cs` |
| `src/BrimDeck/MainWindow.xaml.cs` | `src/BrimDeck/RegisteredPanelWindow.Compact.cs` |
| `src/BrimDeck/MonitorDraw.cs` | `plugins/readings/MonitorDraw.cs` |
| `src/BrimDeck/MonitorGauges.cs` | `plugins/brimdeck.monitor/Views/MonitorGauges.cs` |
| `src/BrimDeck/MonitorPanel.cs` | `plugins/brimdeck.monitor/MonitorPlugin.cs` |
| `src/BrimDeck/MonitorProcesses.cs` | `plugins/brimdeck.monitor/Views/MonitorProcesses.cs` |
| `src/BrimDeck/MonitorStrip.cs` | `plugins/brimdeck.monitor/Views/MonitorStrip.cs` |
| `src/BrimDeck/MonitorView.Grid.cs` | `plugins/brimdeck.monitor/Views/MonitorView.Grid.cs` |
| `src/BrimDeck/MonitorView.cs` | `plugins/brimdeck.monitor/Views/MonitorView.cs` |
| `src/BrimDeck/MusicVisuals.cs` | `plugins/brimdeck.music/MusicPageDrawing.cs; plugins/brimdeck.usage/UsagePlugin.cs` |
| `src/BrimDeck/Native/AudioLevelMeter.cs` | `plugins/brimdeck.music/Native/AudioLevelMeter.cs` |
| `src/BrimDeck/Native/DesktopSources.cs` | `plugins/brimdeck.usage/Native/DesktopSources.cs` |
| `src/BrimDeck/Native/DingTalkMessages.cs` | `plugins/brimdeck.notices/Native/DingTalkMessages.cs` |
| `src/BrimDeck/Native/DingTalkVfs.cs` | `plugins/brimdeck.notices/Native/DingTalkVfs.cs` |
| `src/BrimDeck/Native/DiskActivityReader.cs` | `plugins/brimdeck.monitor/Native/DiskActivityReader.cs` |
| `src/BrimDeck/Native/MediaSessions.cs` | `plugins/brimdeck.music/MusicViews.cs; MusicDesktopSources.cs` |
| `src/BrimDeck/Native/ProcessLoopbackCapture.cs` | `plugins/brimdeck.music/Native/ProcessLoopbackCapture.cs` |
| `src/BrimDeck/Native/ProviderSecrets.cs` | `src/BrimDeck/Native/ProviderSecrets.cs` |
| `src/BrimDeck/Native/ShellAppIcon.cs` | `plugins/brimdeck.notices/Native/ShellAppIcon.cs` |
| `src/BrimDeck/Native/StorageReader.cs` | `plugins/brimdeck.monitor/Native/StorageReader.cs` |
| `src/BrimDeck/Native/SystemSampler.cs` | `plugins/brimdeck.monitor/Native/SystemSampler.cs` |
| `src/BrimDeck/Native/TraeSqliteFiles.cs` | `plugins/brimdeck.usage/Native/TraeSqliteFiles.cs` |
| `src/BrimDeck/NoticeCenter.cs` | `plugins/brimdeck.agent/AgentPlugin.cs; plugins/brimdeck.notices/NoticesPlugin.Samples.cs` |
| `src/BrimDeck/PageHandover.cs` | `plugins/brimdeck.usage/Views/PageHandover.cs` |
| `src/BrimDeck/SettingsAgents.Styles.cs` | `plugins/brimdeck.agent/AgentSettingsView.Styles.cs` |
| `src/BrimDeck/SettingsMonitor.cs` | `plugins/brimdeck.monitor/MonitorSettingsFigurePicker.cs` |
| `src/BrimDeck/SettingsNotices.cs` | `plugins/brimdeck.notices/NoticesPlugin.SettingsSources.cs` |
| `src/BrimDeck/SettingsShelfLayout.cs` | `plugins/brimdeck.shelf/ShelfSettingsView.Layout.cs` |
| `src/BrimDeck/SettingsWeather.AddCity.cs` | `plugins/brimdeck.weather/WeatherSettingsView.AddCity.cs` |
| `src/BrimDeck/SettingsWeather.cs` | `plugins/brimdeck.weather/WeatherSettingsView.cs` |
| `src/BrimDeck/ShelfArrangementPreview.cs` | `plugins/brimdeck.shelf/ShelfArrangementPreview.cs` |
| `src/BrimDeck/UsagePanel.cs` | `plugins/brimdeck.usage/Views/UsagePanel.cs` |
| `src/BrimDeck/WeatherPanel.cs` | `plugins/brimdeck.weather/CompactWeatherBadge.cs` |
| `src/BrimDeck/WeatherView.Hours.cs` | `plugins/brimdeck.weather/WeatherView.Hours.cs` |
| `src/BrimDeck/WeatherView.Now.cs` | `plugins/brimdeck.weather/WeatherView.Now.cs` |
| `tests/BrimDeck.IslandChecks/CompactLineChecks.cs` | `tests/BrimDeck.IslandChecks/CompactLineChecks.cs` |
| `tests/BrimDeck.Tests/AgentHookTests.cs` | `tests/BrimDeck.Tests/AgentHookTests.cs` |
| `tests/BrimDeck.Tests/AgentShowTests.cs` | `tests/BrimDeck.Tests/AgentShowTests.cs` |
| `tests/BrimDeck.Tests/BrandsGapTests.cs` | `tests/BrimDeck.Tests/BrandsGapTests.cs` |
| `tests/BrimDeck.Tests/CompactReadingTests.cs` | `tests/BrimDeck.Tests/CompactReadingTests.cs` |
| `tests/BrimDeck.Tests/CompactTextRuleTests.cs` | `tests/BrimDeck.Tests/CompactTextRuleTests.cs` |
| `tests/BrimDeck.Tests/ConfiguredProviderTests.cs` | `tests/BrimDeck.Tests/ConfiguredProviderTests.cs` |
| `tests/BrimDeck.Tests/CoreMatrixTests.cs` | `tests/BrimDeck.Tests/CoreMatrixTests.cs` |
| `tests/BrimDeck.Tests/DeviceProtocolTests.cs` | `tests/BrimDeck.Tests/DeviceProtocolTests.cs` |
| `tests/BrimDeck.Tests/DownloadRouteTests.cs` | `tests/BrimDeck.Tests/DownloadRouteTests.cs` |
| `tests/BrimDeck.Tests/ExpandedGridTests.cs` | `tests/BrimDeck.Tests/ExpandedGridTests.cs` |
| `tests/BrimDeck.Tests/InstallerUpdateTests.cs` | `tests/BrimDeck.Tests/InstallerUpdateTests.cs` |
| `tests/BrimDeck.Tests/MediaAppTargetTests.cs` | `tests/BrimDeck.Tests/MediaAppTargetTests.cs` |
| `tests/BrimDeck.Tests/MusicTests.cs` | `tests/BrimDeck.Tests/MusicTests.cs` |
| `tests/BrimDeck.Tests/NoticeDingTalkTests.cs` | `tests/BrimDeck.Tests/NoticeDingTalkTests.cs` |
| `tests/BrimDeck.Tests/NoticeFilterTests.cs` | `tests/BrimDeck.Tests/NoticeFilterTests.cs` |
| `tests/BrimDeck.Tests/NoticePageFocusTests.cs` | `tests/BrimDeck.Tests/NoticePageFocusTests.cs` |
| `tests/BrimDeck.Tests/PanelThemeTests.cs` | `tests/BrimDeck.Tests/PanelThemeTests.cs` |
| `tests/BrimDeck.Tests/PlaceSearchTests.Recorded.cs` | `tests/BrimDeck.Tests/PlaceSearchTests.Recorded.cs` |
| `tests/BrimDeck.Tests/PlaceSearchTests.cs` | `tests/BrimDeck.Tests/PlaceSearchTests.cs` |
| `tests/BrimDeck.Tests/Program.cs` | `tests/BrimDeck.Tests/Program.cs` |
| `tests/BrimDeck.Tests/QoderUsageTests.cs` | `tests/BrimDeck.Tests/QoderUsageTests.cs` |
| `tests/BrimDeck.Tests/ShelfTests.cs` | `tests/BrimDeck.Tests/ShelfTests.cs` |
| `tests/BrimDeck.Tests/StorageTests.cs` | `tests/BrimDeck.Tests/StorageTests.cs` |
| `tests/BrimDeck.Tests/StripAdmissionTests.cs` | `tests/BrimDeck.Tests/StripAdmissionTests.cs` |
| `tests/BrimDeck.Tests/SystemMonitorTests.cs` | `tests/BrimDeck.Tests/SystemMonitorTests.cs` |
| `tests/BrimDeck.Tests/TraeUsageTests.cs` | `tests/BrimDeck.Tests/TraeUsageTests.cs` |
| `tests/BrimDeck.Tests/VramFigureTests.cs` | `tests/BrimDeck.Tests/VramFigureTests.cs` |
| `tests/BrimDeck.Tests/WeatherCacheTests.cs` | `tests/BrimDeck.Tests/WeatherCacheTests.cs` |
| `tests/BrimDeck.Tests/WeatherPageTests.cs` | `tests/BrimDeck.Tests/WeatherPageTests.cs` |
| `tests/BrimDeck.WindowsTests/AppIconChecks.cs` | `tests/BrimDeck.WindowsTests/AppIconChecks.cs` |
| `tests/BrimDeck.WindowsTests/AudioMeterChecks.cs` | `tests/BrimDeck.WindowsTests/AudioMeterChecks.cs` |
| `tests/BrimDeck.WindowsTests/BrimDeck.WindowsTests.csproj` | `tests/BrimDeck.WindowsTests/BrimDeck.WindowsTests.csproj` |
| `tests/BrimDeck.WindowsTests/HandoverScaleChecks.cs` | `tests/BrimDeck.WindowsTests/HandoverScaleChecks.cs` |
| `tests/BrimDeck.WindowsTests/NoticeRowBatchTests.cs` | `保留现行 NoticePanels 源链接夹具；真实列表由 NoticeFocusVisualChecks 覆盖` |
| `tests/BrimDeck.WindowsTests/Program.cs` | `tests/BrimDeck.WindowsTests/Program.cs` |
| `tests/BrimDeck.WindowsTests/ProviderSecretsChecks.cs` | `tests/BrimDeck.WindowsTests/ProviderSecretsChecks.cs` |
| `tests/BrimDeck.WindowsTests/TemperatureChecks.cs` | `tests/BrimDeck.WindowsTests/TemperatureChecks.cs` |
