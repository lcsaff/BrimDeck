# BrimDeck 核心与插件旧代码清理实施计划

> 实施者可用 `executing-plans` 按阶段执行。每一批都从已记录的基线出发，提交可独立构建和回退的改动。

**目标**　在保留现有用户行为、插件热插拔和旧数据可读性的前提下，让每段生产逻辑有一个可识别的维护位置，删除已经失去消费者的旧实现。

**架构选择**　沿用一个 Git 仓库和一个解决方案。宿主管窗口、注册、包生命周期和共用服务；各插件管业务、视图、设置语义和业务数据；确实跨模块使用的接口、数据类型和组件有明确的共享位置。拆分远程仓库和改变发布版本策略属于另外的决策。

**技术范围**　Windows x64、.NET 10、WPF、MSBuild、PowerShell、官方插件包及其桌面验收程序。

### 后续会话所需上下文

当前工作树为 `C:/Users/BuildPC/.codex/worktrees/plugin-boundary-cleanup/BrimDeck`，分支为 `codex/plugin-boundary-cleanup`。从模块化检查点 `61c4604d` 开始，首批已提交 `0f3fd4c5`。用户正在原工作区调整设置界面，本分支处理接口和生产依赖；设置窗口、设置视图、资源字典及样式键的迁移等用户完成调整后继续。

目标是插件开发依靠公开接口、组件和说明即可工作。保留单仓库、包生命周期、旧用户数据和现有降级语义。通知能力通过共享接口发现，普通通知走 `desktop.Post`，必需依赖在清单声明。本轮执行范围是原有剩余 20 条桌面宿主私有源码引用；后续旧主窗口删除、全量配置解耦及发布验收仍按下文阶段推进。

原有失败基线包括 DevicesTests 的复选框查找，以及 WindowsTests 的 readings-packages 模式中 6 项设置预览/编辑检查。不要通过修改设置界面解决本轮依赖迁移的验收。

**插件开发的交付标准**　开发者拿到公开程序集、组件说明和最小示例后，就能编写业务页、紧凑视图、设置表单并调用共享能力。消费方只知道契约和受支持的组件。以独立目录中的示例工程验证，编译时仅提供发布的契约、公开依赖和框架库；运行时仍按官方包加载规则验收。

### 两类依赖的处置

| 现状 | 处置顺序 | 验收 |
|---|---|---|
| 插件通过 `Compile Include` 编入宿主私有源码 | 从 `61c4604d` 的 5 个插件工程、28 条桌面宿主源链接开始。共享 WPF 能力优先放入已有公开桌面组件程序集。领域绘制归领域所有者；原生行为只暴露调用方确实需要的接口。 | 用 MSBuild 求值后的 `Compile.FullPath` 检查所有插件和业务子工程，同时审查导入 targets 与间接的项目引用。最终零插件编译宿主私有源码；已有的共享组件通过程序集使用。 |
| 插件通过字符串使用宿主内部样式和资源 | 盘点 `Style(string)`、`FindResource`、`SetResourceReference`、XAML 的资源键及 pack URI，区分包内自有资源与宿主资源。以音乐的 `SettingsClockSwatch` 为首个例子。优先复用已有语义控件，没有对应控件时定义公开样式角色并由宿主映射到当前资源。先提供兼容映射，逐包迁移后移除旧映射。 | 独立示例可以渲染标准设置组件；插件仅引用自己定义的键或有文档、可测试的公共角色。重命名宿主内部资源后，示例、已迁移插件和主题切换仍通过。 |

设置界面正在并行调整。本轮只读盘点设置窗口、插件设置视图和资源字典；其映射与调用方迁移放在界面工作合流后实施。样式键改名与兼容映射须同批验证。

### 可复用能力如何发现

通知是插件向应用提供的可选能力。提供者实现共享契约 `INoticesDesktop`，运行时按接口查询已激活的插件实例；清单的贡献 ID 用于页面和后台入口等注册。消费方通过 `desktop.Post(input)` 投递普通提醒；需要操作通知时，再查询当前提供者。不要把实例长期缓存到下一次插件激活。

| 场景 | 现有行为与验收 |
|---|---|
| 通知包可用 | 投递给提供者，遵循其过滤、暂停和静默设定。被过滤时不再向面板重复投递。 |
| 普通投递时缺少提供者 | `desktop.Post` 走临时面板提示。其他包可以按业务条件决定是否投递；后台无需反复提示用户安装。 |
| 用户主动请求只有通知中心才能完成的操作 | 查询结果为空时，按操作选择隐藏入口或说明缺少哪项能力。此为交互设计准则；现有各插件的表现按用例逐项确认。 |
| 插件整体缺少必需依赖 | 在 `plugin.json` 声明包 ID 和版本范围；宿主阻止激活并记录具体原因。以 `sync → shelf` 验证停用、移除和重装。 |

新增可复用能力时，先明确公开契约、提供者缺席语义和激活生命周期。宿主通用查找机制可以复用，调用方需要能引用同一份共享契约。是否要让宿主自己的界面消费该能力，单独决定。

### 首批执行记录 · 2026-12-03

- 从已包含模块化改动的提交 `61c4604d` 独立检出，使用 .NET SDK 10.0.404 成功构建 Release。第一节的 781 项未跟踪文件是较早工作区的快照，该检查点已收录它们。
- 将 `PromptTimer` 和 `SpokenPeer` 移入 `BrimDeck.DesktopContracts`，供宿主和插件按公开类型调用；将仅供监控、设备及其测试编译的 `MonitorDraw.cs` 归入 `plugins/readings/`。5 个插件工程的宿主私有源码链接从 28 条减至 20 条。
- 独立业务插件示例现在支持 `PublicApiDirectory`。CI 将示例的工程和源码复制到仓库外，再使用公开程序集编译。另以独立 WPF 消费者实测计时器启停与无障碍名称，基线编译缺少这两个类型，迁移后编译和运行均通过。
- 设置界面本轮只做只读盘点。仅 C# 中形如 `.Style("固定键")` 的调用就有 84 处，分布于 11 个包，涉及 18 个不同键。该数目未计入动态键、资源绑定和 XAML。下一批从 `SettingsClockSwatch` 等公开角色的兼容映射开始，与正在进行的界面改动协调后迁移。
- 独立基线及改动后均重现两组设置相关问题：DevicesTests 查找“读取电量”复选框失败；WindowsTests 的 `--only readings-packages` 均为 11 项通过、同样 6 项设置预览/编辑断言失败。两者分别记录，不将已有失败计为清理通过。
- 改动后 Release 解决方案构建通过。核心 7767 项、插件宿主 27 项、原生媒体 91 项、Windows hosted 子集 306 项通过；官方包和时钟独立测试通过。完整发布 ZIP、安装程序和人工桌面验收仍属后续发布阶段。

### 第二批执行记录 · 私有源码依赖

- 原有剩余 20 条引用中，本批迁移 18 条。进程快照、应用识别、显示器、进程窗口激活、弹出层鼠标监听、绘制辅助功能和岛形表面组件由公开的 `BrimDeck.DesktopContracts` 程序集提供。类型暂沿用 `BrimDeck` 和 `BrimDeck.Native` 命名空间，组件的程序集归属以公开桌面程序集为准。
- `FrameMotion` 是拥有自己回调列表的实例，`CompactLineMetrics` 接收字体和字体版本委托。宿主保留薄适配器；监控、设备分别拥有组件实例。不同插件停用时各自清理动画，字体缓存随各自视图更新。使用方无须了解宿主的字体类和帧时钟实现。
- `MonitorLog` 归监控包，`NoticeSenderIds` 归通知包。删除与公开进程快照、应用识别完全重复的音乐和用量包副本；音乐的媒体匹配保留为包内的 `MusicAppIdentity`，通过公开进程查询组合业务逻辑。
- 剩余 2 条为日程包的 `AgendaFields.cs` 和 `InkCentredText.cs`。它们涉及表单和排版，等待界面调整完成后迁移。样式键保持原计划的后续处理顺序。
- `scripts/Test-PluginSourceBoundary.ps1` 对所有插件工程求值后的 Compile 和 ProjectReference 检查宿主源码及宿主工程引用，CI 接入该检查。仅上述日程工程的两项保留显式例外；独立业务示例继续按公开二进制接口编译。
- 仓库外的公开组件消费者已验证进程查询、身份识别、文字基线、岛形几何及两个帧时钟的隔离。Release 解决方案构建通过；核心 7767 项、Windows hosted 306 项、原生媒体 91 项、插件宿主 27 项通过，官方包及独立时钟检查通过。边界检查对 30 个插件和子工程求值，确认仅余上述两项例外；仓库外的示例插件仅引用公开程序集构建通过。
- 完整核心检查发现飞书来源检查仍读取 ProcessWindows 和 NoticeSenderIds 的旧源码路径；已改到新的所有者，并重新通过整套核心检查。用户的设置视图、窗口和资源字典在本批均无内容改动。安装程序、发布 ZIP 和人工桌面验收留在后续发布阶段。

公开组件的调用约定如下，后续开发可从这个索引取得 API，无需查看宿主私有实现。

| 公开类型 | 命名空间 | 调用方责任 |
|---|---|---|
| `FrameMotion` | `BrimDeck.DesktopContracts` | 每个包拥有自己的实例；在 WPF 线程调用 Start；回调返回是否继续；停用时调用 StopAll。 |
| `CompactLineMetrics` | `BrimDeck.DesktopContracts` | 构造时提供字体和版本委托。字体改变时提高版本；用 Middle、Above、Baseline、Place 计算和应用文字位置。 |
| `DrawnPeer`、`DrawnPart` | `BrimDeck` | 为自绘元素提供名称、操作和子项；数据结构改变时调用 DrawnPeer.Refresh。 |
| `IslandBorder`、`IslandDecor` | `BrimDeck` | 通过 WPF 属性和公开调色板配置表面；使用 SurfaceClip 取得相同边界的裁剪几何。 |
| `ProcessSnapshot`、`AppIdentity`、`Displays`、`ProcessWindows` | `BrimDeck.Native` | 通过 Read、Describe、Current 和窗口操作等公开方法读取系统信息；在相关功能需要时调用。 |
| `PointerPressObserver` | `BrimDeck.Native` | 传入所属 Dispatcher 与屏幕坐标回调；只在弹出层需要监听时创建，关闭时 Dispose。 |

## 1. 审计起点

2026-12-03 工作区位于 `codex/official-plugins-plan`，检查时 HEAD 为 `30900738`。下列数字属于当时的工作树。实施前重新采集，以便纳入并行开发的变化。

| 维度 | 核对到的现状 | 清理时的含义 |
|---|---|---|
| Git | `src/` 和 `plugins/` 共用仓库根；无 Git 子模块。`git ls-files -- plugins` 为空，`git ls-files --others --exclude-standard -- plugins` 有 781 项。新增的契约和加载器目录也尚未跟踪。 | 单独检出当前 HEAD 无法复现眼前的模块化工作区。第一批要收齐构建输入和必要夹具。 |
| 构建与发布 | `plugins/official.txt` 列出 13 个包，包有自己的工程、入口和清单；`src/BrimDeck/OfficialPlugins.targets` 把官方目录与配套包纳入宿主构建。 | 分开构建程序集、分包加载，与独立发版是三件事。以官方清单和发布包确认模块，目录名只作线索。 |
| 桌面源码 | 在 `src/BrimDeck/` 被 `rg --files` 枚举的 334 个 C#/XAML 文件中，146 个进入 Release/x64 宿主的 `Compile`、`Page` 或 `ApplicationDefinition`，188 个未进入这三类输入。 | 188 是待分类范围。还需检查其他工程、其他构建配置、资源路径、工具和测试。 |
| 活跃与退役入口 | `App.Plugins.cs`、`RegisteredPanelWindow.cs`、`SettingsWindow.Modular.cs`、`ToolbarResources.xaml` 和 `Native/TaskbarMirror.cs` 进入当前宿主。`MainWindow.xaml`、`MainWindow.xaml.cs`、宿主下的 `ClockFace.cs`、`MonitorDraw.cs` 未进入上述编译项。 | `ClockFace.cs` 仍被视觉测试链接，`MonitorDraw.cs` 仍被监控与设备插件编译。逐文件追查，特别注意先 Remove 后 Include 的项目项。 |
| 配置与协作 | 插件有按 ID 和方案隔离的设置读写入口；桌面层也暴露可变的整个 `DeckSettings`。邮箱删除账户时会直接清通知规则。Agent 还链接通知包的存储源码。 | 需要分别处理运行时接口、可变数据和构建时源码依赖。只移动目录解决不了后两项。 |

## 2. 按依赖顺序实施

### 第一批 · 固定可重建基线

- [ ] 在仓库根记录 HEAD、分支、`git status --short`、未跟踪文件清单、SDK 版本和已有失败。逐项审阅插件、契约、宿主、打包 targets、脚本、安装器、测试和夹具，把属于本次模块化的工作做成可恢复的 Git 检查点。无关的在制修改单独保留。不要用整树暂存或清理来代替审阅。
- [ ] 从检查点建立独立检出，在没有原工作区 `bin/`、`obj/`、`.artifacts/` 和 `artifacts/` 的条件下还原、构建并运行下方基线。核对包清单中声明的私有 DLL、资源和外部 helper 均能由源码或项目约定的输入产生。
- [ ] 核对 `docs/plans/official-plugins/ownership.md`、`regression.md`、`dev-ui-open-gaps.md`。历史证据单独标记版本；未核实的交互或视觉差异先记基线，再判断本次是否引入退化。同步核对同日设置导航计划对 `SettingsWindow.Modular.cs` 的在制改动。

**退出条件**　独立检出能重建现状，缺失输入和已有失败均能指向具体工程和命令。后续回退点取此检查点，不能用旧 HEAD 覆盖现工作区。

### 第二批 · 逐文件盘点消费者

- [ ] 从 `BrimDeck.sln`、所有 `*.csproj`、`*.targets`、`scripts/` 和 `installer/` 收集消费者。先查 Debug、Release/x64 项目求值，再查 win-x64 publish 的复制项、资源名、WPF pack URI、反射入口、清单字段和读源码的测试。工程外的截图、README 生成工具也算消费者。
- [ ] 在实施记录中为每个候选文件记录“原路径、生产消费者、测试/工具消费者、兼容责任、拟归属、替代实现、验证命令”。文本搜索同时查路径、类型名及资源键。对按约定发现的资源再查打包产物。
- [ ] 分成四类处理：完全无消费者者进入删除批；只有测试或工具引用者先改消费者；仍被生产插件编译者先迁移到真实所有者；旧数据导入、协议及系统恢复功能进入兼容保留清单。所有权不明的文件先留在台账。

可从 Windows 仓库根运行以下只读检查。最后一条会同时列出宿主、插件及测试声明的源链接。

```powershell
git status --short
git ls-files --others --exclude-standard -- plugins src tests scripts
dotnet msbuild src/BrimDeck/BrimDeck.csproj -nologo -p:Configuration=Release -p:Platform=x64 -getItem:Compile,Page,ApplicationDefinition,Resource,Content,EmbeddedResource,ProjectReference
rg -n 'Compile Include=|Page Include=|Resource Include=|ProjectReference Include=' src plugins tests scripts -g '*.csproj' -g '*.targets'
```

**退出条件**　188 项的复核结果均有处置记录；新增、移动或消失的候选能与基线对账。删除清单中的每一项都有替代路径或零消费者证据。

### 第三批 · 先改仍在消费旧实现的代码

| 首批路径 | 处置 | 回归入口 |
|---|---|---|
| `tests/BrimDeck.IslandChecks/BrimDeck.IslandChecks.csproj` 中的旧 ClockFace、CompactStacks、MusicVisuals | 时钟用真实包的视图工厂渲染；紧凑组合用正在运行的宿主组合器；音乐用真实音乐包视图。若旧绘制是必要的历史对照，保留有来源的输入和期望图，或把最小对照夹具显式放进测试目录。 | ClockTests、CompactCompositionTests、IslandChecks 的时钟、工具栏与音乐渲染检查。先记录旧断言及视觉差异，再断开源码链接。 |
| `tests/BrimDeck.WindowsTests/BrimDeck.WindowsTests.csproj` 的 MainWindow.Shadow、MainWindow.PageSwitch | 查清断言是否仍对应当前窗口。将有效断言移至 RegisteredPanelWindow 或对应的现行布局逻辑；已退役的交互记录替代场景后再移除夹具。 | WindowsTests 的 hosted 子集，以及实际桌面的切页、阴影和多屏检查。 |
| `plugins/brimdeck.monitor/BrimDeck.Monitor.csproj`、`plugins/brimdeck.devices/BrimDeck.Devices.csproj`、`plugins/readings/` | 追踪 MonitorDraw、绘制与动效辅助的真实消费者。仅监控/设备共用者归入已有 readings 共享目录；宿主也需要的通用能力交给现有平台实现或中立共享库。核对命名空间、包私有依赖、XAML 资源解析和辅助功能。 | DevicesTests、WindowsTests、IslandChecks 的读数渲染，以及各插件独立加载。 |
| `plugins/brimdeck.agenda/BrimDeck.Agenda.csproj`、`plugins/brimdeck.agent/BrimDeck.Agent.csproj` 及其 Sessions 工程 | 日程专用表单归日程；通知与 Agent 共用的历史文件访问明确单一实现位置。核对未安装通知插件时 Agent 的历史读写，保留旧路径、格式、权限和并发约束。共享代码依赖与必需的运行时插件依赖分别登记。 | AgendaMailTests、AgentTests、通知关闭时的会话上报、历史恢复和退出刷新。 |

- [ ] 对其余插件重复消费者盘点。优先复用现有共享工程和契约，仅为确有多个消费者、生命周期一致的逻辑增加共享实现。移动与行为变更分批提交。
- [ ] 每迁一项，就更新真实消费者、相关测试工程和包清单；跑完对应回归后才移除旧路径。两个同名类型先比对职责、渲染和事件生命周期。

**退出条件**　插件业务和测试都能经当前入口运行。保留的历史对照位于测试范围，每个跨目录生产链接都有归属与原因。

### 第四批 · 删除已退役的桌面入口

- [ ] 按“旧主窗口与页面切换 → 旧业务页面和设置窗 → 旧 XAML、图标、原生适配和辅助类”逐批核对。候选包括 `src/BrimDeck/MainWindow*.cs`、`MainWindow.xaml`、`WeatherPanel.cs`、`SettingsRegistered.cs`；只执行第二、三批已验证的条目。
- [ ] 删除每一小组后同步收缩 `src/BrimDeck/BrimDeck.csproj` 对应的排除项。逐项检查后来重新包含的文件，以及默认 glob 可能重新引入的文件。重跑 Debug、Release 和发布项差异，解释所有新增的程序集类型与资源。
- [ ] 检查 `scripts/readme-media/`、安装器和发布脚本。需要保留的模板、恢复系统横幅的 helper、通知/WSL 协议、兼容命令仍随其生产消费者归属管理。

**退出条件**　退役业务实现已从生产目录移除；仍在使用的设置窗口、工具栏资源、任务栏镜像、原生输入及系统恢复 helper 均能从当前入口运行。

### 第五批 · 收紧配置与插件协作边界

- [ ] 从 `src/BrimDeck.DesktopContracts/DesktopPlatform.cs`、`src/BrimDeck.Core/DeckSettings.PackageOptions.cs`、`PluginSettings.cs` 和每个包的设置视图入手，列出调用方持有其他包可变设定的地方。先迁移实际跨包写入，再逐步缩小读取面。
- [ ] 先处理 `plugins/brimdeck.mail/MailPlugin.cs` 删除邮箱时直接写 `NoticeApps` 的路径。邮箱提供被删除账户的稳定标识，通知规则由其所有者清理。覆盖通知插件在场、缺席后重装，以及重复删除三种情况；按原行为处理缺席期间残留的规则，避免后来复用标识时恢复旧规则。
- [ ] 设置项由插件负责字段、校验、编辑和应用，宿主继续负责按包 ID 与方案分区、原子落盘、备份和恢复。将确属只读的环境信息与可修改的设置分开。按包逐批缩减兼容访问器，每次确认旧配置及插件缺席时的未知字段仍能往返。
- [ ] 明确通知调用语义。普通提醒复用 `DesktopNoticeDelivery.Post`；需要撤回、更新或取得处理结果时使用 `INoticesDesktop`。分别验证通知包启用、已加载但用户关闭提醒、未安装时的原有行为。邮箱、日程、Agent 的可选联动保留各自当前的降级策略；`sync → shelf` 的必需依赖保留清单声明。
- [ ] 保留确有读者的兼容边界，尤其是 `ContributionIds.cs` 的旧枚举映射、旧通知键、方案范围、未知包字段与备份路径。用 `PluginSettingsMigrationTests.cs`、`ConfigBackupTests.cs` 和 `docs/plans/official-plugins/fixtures/` 验证旧配置导入、保存、包卸载保留数据、重装还原及显式清除数据。涉及共享契约签名时，同一次构建重新生成官方目录并验证兼容版本。

**退出条件**　业务包的新增写入能追溯到配置所有者；保留的兼容入口注明调用方和覆盖用例；通知、独立邮箱/日程/Agent、剪贴板同步的降级语义有回归覆盖。

### 第六批 · 验证发布物并把边界检查纳入日常维护

- [ ] 在 `.github/workflows/ci.yml` 的现有 Windows 构建与测试基础上补齐插件宿主和官方包检查。扩展现有架构检查以检测新增的“插件编译宿主私有源码”“宿主直接引用具体插件程序集”“测试重新引用退役入口”。例外逐条给出消费者、原因和测试，新增违规应输出源文件与引用工程。
- [ ] 用干净检出构建同一版本的 Core、完整 Portable 和各官方插件包。复用 `scripts/Test-ModularRelease.ps1` 验证空核心启动、装包/卸包/重装、依赖缺失、核心与完整版宿主一致；再分别验收单时钟、全部插件，以及移除可选通知提供者。
- [ ] 在交互式 Windows 桌面用 `scripts/Test-DevExperience.ps1` 复验通知问答和焦点、工具栏、设置导航与生命周期、主题、音乐、原生滚轮、收起/展开。受桌面会话或设备限制的用例标出原因并在具备条件的机器复验。涉及采样、定时器或卸载时，再用现有性能脚本和同条件基线对比。
- [ ] 更新已有 `docs/plans/official-plugins/ownership.md` 的当前入口或补上当前索引，保留其历史基线标签。构建缓存和临时截图按现有忽略规则处理；逐项核对仍被测试引用的历史夹具。

## 3. 验收命令与回退

在独立检出根目录使用 Windows x64 .NET 10 SDK。先确认 `dotnet --version` 返回 10.x。项目里的多数测试是可执行程序，使用 `dotnet run`。每条命令分别检查退出码。

```powershell
dotnet build BrimDeck.sln -c Release
dotnet run --project tests/BrimDeck.PluginHostTests -c Release
dotnet run --project tests/BrimDeck.OfficialPackageTests -c Release
dotnet run --project tests/BrimDeck.ClockTests -c Release
dotnet run --project tests/BrimDeck.Tests -c Release
dotnet run --project tests/BrimDeck.MediaTests -c Release
dotnet run --project tests/BrimDeck.WindowsTests -c Release -- --hosted
```

修改某个插件时追加对应工程，例如 `dotnet run --project tests/BrimDeck.AgentTests -c Release`。发布验收使用同一次构建的目录。以下变量分别指向含 Core/Portable ZIP 和 update.json 的发布目录、含完整配套包的解包宿主目录、含 BrimDeck.IslandChecks.dll 的测试目录，以及新的证据目录。

```powershell
./scripts/Test-ModularRelease.ps1 -ReleaseDirectory $releaseDir -HarnessDirectory $harnessDir -EvidenceDirectory $modularEvidence
./scripts/Test-DevExperience.ps1 -HostDirectory $publishedHostDir -HarnessDirectory $harnessDir -EvidenceDirectory $desktopEvidence
```

**交付判据**　所有候选都有去向，零消费者旧实现已删除，源码与清单已纳入版本控制，独立检出可重建所有包。核心空载、插件组合、旧数据往返和当前桌面交互均有与该提交匹配的验收结果。保留的兼容代码可说明仍服务哪一种用户数据、协议或发布场景。

**回退办法**　每批记录起止提交、受影响工程、发布包和验收结果。出现跨模块回归时先回退引入问题的一批，再用相同夹具复现。所有迁移和卸载测试使用临时用户数据目录；项目清理只作用于核准的仓库路径。
