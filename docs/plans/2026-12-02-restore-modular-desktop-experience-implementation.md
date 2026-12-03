# BrimDeck 模块化桌面体验还原执行计划

> 执行时使用 `executing-plans`。方框表示待执行任务。功能范围、旧入口和允许的界面调整以[总体方案](2026-12-02-restore-modular-desktop-experience.md)为准。

**目标**　在 Windows x64、.NET 10 和 WPF 上，从一个核心 ZIP 和 13 个独立插件 ZIP 恢复拆分前的桌面体验。第一个可验收版本只需安装时钟，就能从原设置分组控制真实面板并通过升级、重启和重装检查。

**实现边界**　宿主提供窗口、导航、布局位置和插件生命周期。插件通过现有贡献注册和 WPF 视图工厂提供控件、业务值及默认值。按下列顺序推进，每完成一项，把具体操作、预期、实际结果和证据路径写回体验对照表。

## 1. 固定两套可复测的起点

- [x] 从 `artifacts/1.4.0-alpha.2-release` 读取 `update.json`、`SHA256SUMS.txt` 和实物 ZIP。对照 `plugins/official.txt` 核对核心及 13 包摘要，留存完整发布目录供安装脚本和性能比较使用。记录显示器、缩放、语言、主题与电源方案。[现有发布物验收](official-plugins/hot-plug-acceptance.md)
- [ ] 用 `git show 30900738:src/BrimDeck/SettingsWindow.cs` 追踪旧设置路由，在临时 Windows 用户中运行对应 Release。导入 Desk、Side 两套方案，从设置导航、托盘、快捷键和面板逐项操作。对刘海、胶囊、指示条、展开页记录适用条件、正常与空状态。[旧版配置](official-plugins/fixtures/settings.json) · [旧版备份](official-plugins/fixtures/profiles.brimbackup)
- [x] 在隔离数据目录运行改造前的模块化发布物，制作一个真实升级样本。让 Desk 和 Side 使用相反的时钟设置，切换形态，截图并保存退出后的配置。另保留原始配置与备份供各轮重复导入。
- [x] 新建 `docs/plans/official-plugins/experience-parity.md`。下表为行结构，用实际观察填充。状态沿用总体方案中的五类，涉及第三方现场条件时写明所缺设备、账号或权限。

| 旧入口及出现条件 | 操作与预期现象 | 配置作用域及负责方 | 当前发布版表现 | 候选结果、状态及证据 |
|---|---|---|---|---|
| 外观 → 收起 → 刘海，时钟已启用 | 关闭时间，切到胶囊，再切回刘海；分别核对画面与勾选 | 当前方案，时钟插件 | 实测后填写 | 记录样本、两张截图和检查名 |

## 2. 打通空宿主的主设置入口

- [x] 在 `tests/BrimDeck.IslandChecks/OfficialHostChecks.cs` 的 `empty` 场景先加入窗口和分组断言，记录当前打开插件管理的差异。复用真实 WPF Dispatcher 和隔离数据目录。
- [x] 从基线 `src/BrimDeck/SettingsWindow.cs` 迁入外框、标题栏、滚动内容区、键盘焦点和旧样式，先装配通用、外观、收起及两种形态的分组。更新 `src/BrimDeck/BrimDeck.csproj` 的编译项。同步调整宿主测试中依赖旧窗口类型名的断言，继续检查空进程未加载任何业务入口程序集。
- [x] 在 `src/BrimDeck/App.xaml.cs`、`App.Plugins.cs`、`App.Hotkeys.cs` 分别接回主设置打开、启动参数及快捷键切换。把插件管理接到独立入口。覆盖管理窗口已打开时按设置快捷键、主设置最小化后唤起、再次启动以及托盘设置。
- [x] 用空核心 ZIP 验证同一时刻仅有一个主设置窗口，通用页可用，刘海和胶囊分组可定位，时钟控件尚未出现。从设置进入管理页后能选择插件 ZIP。

## 3. 迁移两种形态的时钟设置

- [x] 在 `tests/BrimDeck.Tests/PluginSettingsMigrationTests.cs` 用下表写出回归断言。分别走 `SettingsStore.Load` 和备份导入，检查当前方案投影和非当前方案。先在当前实现运行并记录失败行。

| 样本 | 输入 | 迁移后的预期 |
|---|---|---|
| 拆分前配置 | 刘海开、胶囊关 | 同一方案仍为开、关 |
| 已有布局覆盖 | 刘海覆盖为关、胶囊覆盖为开，插件两字段相反 | 关、开，与升级前面板一致 |
| 部分覆盖 | 只有刘海覆盖为关，通用 `compact.visible` 为开 | 关、开；两处均能随后单独修改 |
| 无通用覆盖 | 只有胶囊覆盖为关，插件刘海字段为开 | 开、关；顺序与其他布局字段保留 |
| 双方案备份、时钟缺席 | 两方案相反，另含未知字段和其他包数据 | 保存、二次加载、装回时钟后仍分属原方案；未知数据保留 |

- [x] 在 `src/BrimDeck.Core/SettingsMigrations.cs` 和 `PluginSettings.cs` 处理旧字段导入及已有模块化格式的读取分支。逐方案按形态覆盖值、通用布尔值、插件字段或原默认值的顺序解析。先算出两处有效值，再写入 `NotchClock`、`CapsuleClock` 并移除已消费的覆盖键。沿用现有原子保存与迁移备份；验证中断后重试及再次读取结果一致。[字段归属](official-plugins/migration.md)
- [x] 更新 `src/BrimDeck/PluginManagerWindow.Panel.cs`、`RegistrationViews.cs` 和时钟插件的读写路径。所有对应控件按正在编辑的方案和形态读取、保存、重置同一字段。切换面板形态前，先验证另一个分组也显示其自己的值。
- [x] 从仓库根目录分别运行 `dotnet run --project tests/BrimDeck.Tests -c Release` 和 `dotnet run --project tests/BrimDeck.ClockTests -c Release`。两项退出码均为 0，再用第 1 步保存的真实样本核对持久化和旧版回滚结果。

## 4. 从发布 ZIP 验收时钟

- [x] 在 `src/BrimDeck.DesktopContracts/DesktopView.cs` 和 `src/BrimDeck/RegistrationViews.cs` 接入页面、分组、形态与排序位置。复用现有贡献 ID、视图工厂和激活作用域。在 `plugins/brimdeck.clock/ClockPlugin.cs`、`ClockSettingsForm.cs` 接入两处原分组与预览。用测试插件贡献一个控件，验证接入第二个包时宿主无需新增业务分支。
- [x] 扩展 `tests/BrimDeck.IslandChecks/Program.cs`、`StandaloneReleaseChecks.cs` 和 `scripts/Test-ModularRelease.ps1`，加入只安装时钟及复用数据目录重启的场景。已有检查从管理窗的 Expander 查找插件设置，迁移后改从用户可到达的主设置分组定位，并独立验证管理窗的安装操作。
- [x] 在新配置、改造前模块化配置、旧备份导入三种起点执行同一组操作：从管理页安装时钟 ZIP，在 Desk 打开刘海时间、关闭胶囊时间，对照真实面板和预览；在 Side 设相反值，再切回 Desk。指示条、展开页均无时间开关。
- [x] 保持时钟设置及预览打开，停用插件，检查控件和视图撤回、焦点可用。重启验证停用状态，重新启用后选择保留数据卸载、从同一 ZIP 重装并重启。核对两方案的顺序、显隐和面板。三条路径的记录齐全即完成首个里程碑。

**发布物复验命令**　在仓库根目录的 PowerShell 7 执行。下面使用现有发布说明的版本号，每次生成新的本地输出目录。完整输出含验收脚本读取的便携 ZIP 和版本清单。

```powershell
$releaseDir = Join-Path $PWD ("artifacts/experience-" + [guid]::NewGuid().ToString("N"))
./scripts/Publish-Release.ps1 -Version '1.4.0-alpha.2' -OutputDirectory $releaseDir
dotnet build tests/BrimDeck.IslandChecks/BrimDeck.IslandChecks.csproj -c Release
$harnessDir = 'tests/BrimDeck.IslandChecks/bin/Release/net10.0-windows10.0.22621.0'
./scripts/Test-ModularRelease.ps1 -ReleaseDirectory $releaseDir -HarnessDirectory $harnessDir
```

## 5. 迁回剪贴板与同步，补齐设置导航

- [x] 对照旧版 `SettingsShelf.cs`、`SettingsShelfLayout.cs`、`SettingsShelfRules.cs` 和 `SettingsClipboardSync.cs`，在 `plugins/brimdeck.shelf` 恢复排布与预览、记录、排除、文件中转，在 `plugins/brimdeck.sync` 恢复同步控制。依次核对展开外观分组、专属页面、方案值和全局值。
- [x] 在 `tests/BrimDeck.ShelfPluginTests` 及 IslandChecks 的 `shelf`、`sync` 场景复测。只装中转时执行本机复制、拖放和文件操作；加装同步后验证配对和传输；停用同步后重复本机操作。停用中转时核对依赖提示、同步撤回和重新启用后的恢复。
- [x] 迁回其余核心设置页、旧搜索词和深链接。导航上段列核心页，下段列启用包专属页，各段按旧相对顺序排列。分别从搜索、深链接和键盘到达同一分组，检查重置、取消、重开与换方案；卸载目标包后旧链接应定位到它的管理条目。

## 6. 恢复宿主形态与位置交互

> 2026-12-03 后续状态：本节原宿主状态机、各层过渡、四边握柄和工具栏已迁回，匹配宿主 51 项受控交互检查通过。方框仍未勾选是因为本项同时要求真实桌面操作及双屏核验；具体源码、发布物与桌面访问阻塞见 [本轮验收](official-plugins/dev-restoration-acceptance-20261203.md)。

- [ ] 在 `src/BrimDeck/RegisteredPanelWindow.cs` 实现基线 `MainWindow.Peek.cs` 和 `MainWindow.xaml.cs` 中的切换。按「指示条 → 探出胶囊或刘海 → 展开页 → 收起」测试悬停、点击、移出、焦点、边缘定位、尺寸和过渡动效。覆盖无展开页、单页、多页及正常与空状态。
- [x] 给指示条接入可随插件启停撤回的绘制位置。用测试贡献先验证显示及撤回，再在第 7 步用真实音乐播放进度验证。停用贡献后重复整条探出路径。
- [ ] 运行 `dotnet run --project tests/BrimDeck.IslandChecks -c Release -- line` 检查收起栏。另以默认和用户方案操作真实面板，核对缩放、主题、滚轮、切页与位置快捷键。双屏时把 Desk、Side 分配到不同屏，移动指针按同一快捷键，记录每次实际命中的屏幕和页面。[双屏步骤](official-plugins/performance.md)

## 7. 按包恢复并逐批验收

每批先在对应的 `official-host` 场景复现差异，再在所列包目录迁入控件、视图及回调。每个旧入口各做一次原位置操作、停用撤回和重启复验，把默认与用户方案截图挂到对应行。表中测试项目均位于 `tests/`。

| 顺序与包目录（均位于 `plugins/`） | 实现与可观察结果 | 回归入口 |
|---|---|---|
| 1 · `brimdeck.themes`、`brimdeck.monitor`、`brimdeck.devices` | 从当前主题新建、预览、编辑、删除；调整监控网格与单位；修改设备匹配规则并观察已打开的电量预览更新。覆盖缺传感器及低电量状态。 | `official-host themes/monitor/devices` 分别运行，另跑 `BrimDeck.DevicesTests`、Windows 检查。[监控](official-plugins/monitor-layout.md) · [设备](official-plugins/devices-rules.md) |
| 2 · `brimdeck.music`、`brimdeck.usage` | 核对播放页、封面、歌词、均衡器、手势和各播放器控制。播放有时间轴的曲目，观察指示条进度更新；停用音乐后进度消失、指示条仍可操作。用量按来源分别核对账户接入、统计、额度、定价、刷新及错误状态。 | `official-host music/usage`，`BrimDeck.MusicTests`、`BrimDeck.UsageTests`。[音乐来源](official-plugins/music-sources.md) · [用量来源](official-plugins/usage-sources.md) |
| 3 · `brimdeck.notices`、`brimdeck.agent`、`brimdeck.mail` | 核对通知效果、声音、来源、历史、按钮、静默和解锁汇总。分别记录微信与钉钉的内容和操作差异。验证 Agent 审批、取消、超时；用测试邮件验证收件提醒。 | `official-host notices/agent/mail`，`BrimDeck.AgentTests`、`BrimDeck.AgendaMailTests`。[通知来源](official-plugins/notices-sources.md) |
| 4 · `brimdeck.weather`、`brimdeck.agenda` | 更换地点和来源，核对预报与提醒；在月历中编辑待办、备注，验证键盘保存与取消。对比收起形态中的尺寸与更新时间。 | `official-host weather/agenda`，IslandChecks 的 `weather-preview`、`BrimDeck.AgendaMailTests`。 |

例如，以下命令复测音乐包。其他包将 `music` 替换为表中对应的单个场景名，使用与测试宿主目录匹配的 Release 构建。

```powershell
dotnet build BrimDeck.sln -c Release
$desktopDir = 'src/BrimDeck/bin/Release/net10.0-windows10.0.22621.0'
dotnet run --project tests/BrimDeck.IslandChecks -c Release -- official-host music $desktopDir
dotnet run --project tests/BrimDeck.MusicTests -c Release
```

## 8. 验收最终发布物和性能

- [x] 用第 4 步命令生成最终候选并复验独立 ZIP。运行 `BrimDeck.Tests`、`BrimDeck.WindowsTests`（托管与桌面两种入口）、`BrimDeck.PluginHostTests`、`BrimDeck.OfficialPackageTests` 和各批专项。逐项记录命令、退出码、宿主与 ZIP 摘要。
- [x] 在隔离目录验证零包、单包、中转加同步以及 13 包齐全。逐包执行停用、卸载、保留数据重装、清除数据重装及进程重启。核对其他包继续工作、缺席包数据保留，清除数据只影响目标包声明的数据。用配置副本完成旧版导入、升级和回滚，核对两个方案。
- [x] 在 `scripts/Measure-PluginPerformance.ps1` 为每轮增加第二次启动，复用第一次退出后的数据目录。对改造前与最终候选分别用同一版本的 `tests/BrimDeck.PerformanceProbe`、同一显示器和[性能样本](official-plugins/fixtures/performance.json)各测三轮。分别列首次入库、日常启动、收起 CPU 和工作集的三轮值及中位数。
- [x] 对每轮记录 `FirstRenderingCallbackMs` 与布局后的 `FirstAgendaFrameMs`。后者逐轮核对 **234 ms** 历史上限；同时报告相对改造前 13 包同口径中位数的变化，已有发布记录为 **73.8、88.6、64.8 ms**，中位数 **73.8 ms**。能复现的退化附分段耗时和处理结果。[实测记录](official-plugins/hot-plug-acceptance.md)
- [x] 将核心 ZIP、13 个插件 ZIP、对照表、截图、操作及性能记录和剩余差异清单一并交付。真实账号、远端邮件、双设备传输及双屏操作逐项记录现场结果；缺少条件时标为「待现场验证」。能力变化项单列给用户确认。

## 本轮验收记录

2026-12-03 自动检查记录（不等于体验验收通过）：发布、源码专项、19 个 WPF 场景、独立 ZIP 生命周期与六次候选性能采样完成。发布摘要 18 项复算一致；日程首帧最大 112.2 ms。日常启动首帧中位数较本轮基线增加 20.1 ms，已保留分段数据与处理结论。

见[体验对照表](official-plugins/experience-parity.md)。源码专项和发布包检查通过，但宿主体验还原未完成。2026-12-03 用户反馈后核对原版源码，已确认刘海指针退出、点击门控和形态动效存在实现差异；第 6 节重新打开。既有日志证明各自检查结果，不证明与原版体验一致。现场条件之外的这些宿主缺口必须先修复，不能归入待现场验证。

## 反馈后的重新验收与现场条件

### 用户反馈后的重新验收

本计划第 8 节的已勾选记录属于用户反馈前的候选，不能用于证明后续源码或新发布物已验收。新一轮必须重新完成以下检查后再交付：

- [x] 使用最新源码打出核心和 13 个独立插件 ZIP，并重新核对摘要、安装与重启生命周期。最终 R11 目录与 18 项摘要见[本轮验收](official-plugins/dev-restoration-acceptance-20261203.md)，独立 ZIP 验证退出 0，含新配置、旧备份、升级和旧程序回滚。
- [x] 对最新匹配宿主/插件运行完整设置路由，拒绝任何视图工厂异常或回退标签；验证原版弹窗、重置及方案作用域。最终 25 路由无失败和运行时错误，完整设置生命周期及主题检查通过；实体输入另列。
- [ ] 对照上游 dev `6b1be599` 的实际窗口，复核所有展开页、收起形态、提示及宽度退化；保留截图和捕获范围。
- [ ] 复验悬停打开、移出收起、两种状态边缘调整、无收起按钮，以及仅封面、窄栏和插件停用等边界。
- [ ] 对最终发布物复测性能；如当前会话条件不允许，明确记录条件及未执行项目，不引用旧结果充当本轮结果。

R11 已生成并完成软件侧重新验收；[14 场景结果](../../artifacts/dev-restored-r11-acceptance.json) 为 12 个通过、2 个桌面阻塞。上面后三项仍未勾选，表示包含桌面合成、实体输入和性能的完整验收尚未结束：代理运行在远程桌面会话 2，而用户先前解锁的是本机控制台，当前仍返回 GetCursorPos 拒绝访问及窗口激活失败。已请求恢复正确远程会话，不以旧性能或受控 WPF 截图替代这些项目。

### 待现场验证的明确条件

- [ ] 在可运行 `30900738` Release 的独立 Windows 账户中，完成旧单体全部设置与四种形态的实体操作和逐帧视觉对照；旧源码路由、配置／备份样本和原发布物已保留。
- [ ] 使用获授权的真实音乐、AI 用量、微信／钉钉／飞书账号及客户端版本复核在线结果、聊天定位／回复／草稿保护、来电和额度；Windows 通知授权与 WSL 发行版也需现场授权。
- [ ] 使用可收件的远端测试邮箱和两台已配对设备，验证真实收件、同步与跨设备文件传输；现有本机和受控协议夹具已通过。
- [ ] 使用两个连接到同一 Windows 会话的显示器及实体触控板／鼠标，复核不同方案的位置快捷键、边缘手势和触控切换。
- [ ] 在有对应传感器和设备的机器，以管理员权限复核增强传感器安装、缺传感器与低电量实读；基础读数与设备规则测试已通过。
