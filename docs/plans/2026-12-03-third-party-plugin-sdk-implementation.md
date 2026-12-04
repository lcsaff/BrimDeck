# BrimDeck 首版第三方插件平台执行文档

> 执行方式：按任务依赖顺序实施。使用 `executing-plans` 时，以每项的验证结果作为检查点。

**交付目标**　第三方作者用公开 SDK 独立开发和分发插件。用户在同一份已发布的 BrimDeck 上完成安装、运行和更新，全程无需重编宿主。

**架构**　BrimDeck 管理包、进程、页面和用户设置。第三方包通过版本化协议贡献页面和命令，业务在独立进程内运行。先交付通用平台，再用外部项目 Hy-MT2 的两个版本证明这条链路。

**技术栈**　Windows x64、.NET 10、C#、WPF、Windows 命名管道、ZIP、PowerShell。依据为[已确认的设计](./2026-12-03-third-party-plugin-sdk-hy-mt2-design.md)，宿主代码基线为 `b766ac0a`。

---

## 执行约定

- 下文宿主路径相对于 `D:\Projects\BrimDeck`，实验项目路径相对于 `D:\Projects\hy-mt2-widget`。标有“新增”或“拟建”的文件、命令和测试入口由对应任务实现。所有框均为待办。
- 任务 1–7 在宿主仓库实施。每项先添加能暴露缺口的用例，确认因预期原因失败，再实现、重跑并记录结果。按通过的任务形成独立变更。任务 8 起使用封存的宿主和公开 SDK。若实验暴露宿主缺口，回到对应任务，重新封存并从头验证两版插件。
- 首版按本地文件分发。建议扩展名 `.brimplugin`，内容为 ZIP。为避免用户机依赖开发环境，验证用插件发布为自包含 win-x64 程序。模板、打包器和协议名称均为本计划拟定。
- 使用专用临时用户或全新测试配置运行安装与清理测试。封存基线包含发行文件清单和摘要；插件存储、用户设置、日志等运行时可写目录单独记录。

## 任务 1　建立基线与独立验收入口

**位置**　已有 `.github/workflows/ci.yml`、`tests/BrimDeck.PluginHostTests/Program.cs`、`tests/BrimDeck.OfficialPackageTests/Program.cs`。新增 `tests/ThirdPartyAcceptance/`，在其中维护发行验收脚本和独立的 Windows UI 自动化驱动。

- [ ] 在 Windows x64 上确认当前选中的 SDK 为 10.x。在 PowerShell 从宿主根目录分别运行以下命令，记录提交、SDK、每条命令的退出码和测试摘要。现有两个测试项目是可执行程序。

  ```powershell
  dotnet --version
  dotnet build BrimDeck.sln -c Release
  dotnet run --project tests/BrimDeck.PluginHostTests -c Release
  dotnet run --project tests/BrimDeck.OfficialPackageTests -c Release
  ```
- [ ] 把验收拆成三个环境：宿主构建机产出宿主、SDK、摘要清单和独立测试驱动；作者机只接收 SDK 和插件源码；用户机只接收发行物、插件包和预编译驱动。用户机从正常插件管理界面执行操作。
- [ ] 编写第一条外部验收：在旧宿主查找“从文件安装”并尝试导入一个未登记 ID。记录旧版缺少未知包安装路径的结果。现有 `tests/OfficialBusinessFixture/Check-IndependentBusiness.ps1` 会改官方清单并重建宿主，继续用作官方包回归。

**完成条件**　能区分旧版缺少功能、基线回归失败和构建环境缺失。最终验收可以在用户机没有 SDK 和源代码的条件下运行。

## 任务 2　发布契约草版与独立打包工具

**位置**　新增 `src/BrimDeck.PluginSdk/`、`tools/BrimDeck.PluginPack/`、`templates/third-party-plugin/`、`docs/plugin-sdk/v1.md` 和 `tests/BrimDeck.ThirdPartyTests/`。将相关工程加入 `BrimDeck.sln`。新测试项目沿用仓库控制台检查方式，按下文的组名分派测试，断言失败返回非零退出码。

- [ ] 在 SDK 中定义清单、贡献声明、生命周期、命令/取消、页面事件与状态、按包设置/凭据和日志。固定 v1 的 JSON 字段、必填项、大小上限、错误码、协议版本范围及可忽略的可选字段。在文档中提供可编译模板与对应的线上消息示例。
- [ ] 以如下最小清单作为往返序列化测试输入。打包器读取自包含发布目录并写入文件清单及 SHA-256，阻止将开发机配置或密钥自动收录进包。

  ```json
  {"id":"example.counter","version":"1.0.0","name":"Counter","author":"Example",
   "protocol":{"min":1,"max":1},"entry":"Counter.exe",
   "contributions":[{"kind":"command","id":"example.counter.increment","title":"Increment"}]}
  ```
- [ ] 用消费端模板处理一次命令，并构造带文本输入、只读输出、按钮和设置的页面。在仓库外的新目录，仅从本地 SDK 发行源还原模板，构建并打包。记录生成物依赖，检查其中无 BrimDeck 内部工程或构建输出路径。
- [ ] 打包器和宿主共用清单解析、路径规范与兼容性判断。测试缺入口、文件与清单不符、重复 ID、未知必填协议和兼容的新增字段。

**验证**　运行 `dotnet run --project tests/BrimDeck.ThirdPartyTests -c Release -- sdk`，再解开打出的包核对入口和文件摘要。此时产出的是开发用 SDK；任务 7 才封存用于正式实验的 SDK。

## 任务 3　让包存储接受发布时未知的 ID

**位置**　修改 `src/BrimDeck.PluginHost/PluginPackageStore.cs`，新增同目录 `ExternalPackageStore.cs`；参考 `OfficialPackages.cs` 的文件校验与包目录规则。测试组 `store`。

- [ ] 为用户包建立持久索引，记录 ID、版本、内容摘要、来源、启用状态、有效版本和待处理操作。保留内嵌官方目录对官方包的校验及保留命名空间。
- [ ] 分开实现“只读预览”和“确认导入”。预览只读元数据；确认时重新验证实际导入的同一份字节。限制包大小、解压大小和条目数，拒绝越界路径、Windows 路径别名、重复条目、重解析点、入口缺失、官方 ID 或贡献 ID 冲突。检查失败不得启动进程。
- [ ] 写入独立暂存目录，通过验证后原子提交到版本目录。相同 ID、版本、摘要再次安装返回已有记录；同版本不同内容给出明确错误。安装提交前后分别模拟中断，用全新存储实例恢复并核对目录和索引。
- [ ] 测试两个不同用户包并存、禁用状态重启恢复、旧官方安装记录可读，以及清理用户包时其余包的数据仍可读。

**验证**　`dotnet run --project tests/BrimDeck.ThirdPartyTests -c Release -- store`，并重跑任务 1 的官方包测试。空白用户目录能安装一个未知包，重启后只出现一条有效记录。

## 任务 4　把外部进程接入现有插件生命周期

**位置**　修改 `src/BrimDeck.PluginHost/PluginRuntime.cs`，结合 `PluginDefinition.cs`、`PluginActivation.cs`。新增 `ExternalPluginSession.cs` 和用于测试的 `tests/ExternalWorkerFixture/`。测试组 `runtime`。

- [ ] 让运行时建一个宿主侧适配器，根据清单注册入口。现有 `ReconcileAsync` 会同步调用 `Start`，外部进程的启动和握手应异步进行。在锁内记录本次激活代次，锁外等待 I/O，返回时核对代次再提交结果。第一次打开页面和第一次命令并发到达时，共用同一个启动任务。
- [ ] 父进程创建当前用户管道和单次启动凭据，关联预期的子进程。协商协议后分派有大小上限的消息，用请求 ID、激活 ID、页面实例 ID 路由结果；为握手、命令取消和退出设置有界超时。子进程退出时通知运行时并撤回贡献。
- [ ] 使禁用、卸载、进程崩溃和宿主退出共用清理流程。先停止新请求，再撤回入口、取消在途任务、等待或回收子进程。页面临时隐藏只发送可见性变化。
- [ ] 用测试子进程覆盖延迟握手、启动中禁用、异常退出、永不返回、重启后的旧消息和多窗口请求。故障期间仍能执行另一个插件的命令。

**验证**　`dotnet run --project tests/BrimDeck.ThirdPartyTests -c Release -- runtime` 并重跑 `BrimDeck.PluginHostTests`。测试结束时子进程数和注册贡献数回到启动前的值。

## 任务 5　接通桌面管理与公开 UI 契约

**位置**　修改 `src/BrimDeck/App.PackageOperations.cs`、`App.Plugins.cs`、`App.Hotkeys.cs`、`SettingsWindow.DevPluginManagement.cs`、`SettingsWindow.DevPackageActions.cs`（后四项同目录）。增加同目录 `ExternalPluginPage.cs`；接入当前 `RegisteredPanelWindow.cs` 的页面合成。新增 `tests/BrimDeck.IslandChecks/ThirdPartyPageChecks.cs` 并在 `Program.cs` 注册模式。

- [ ] 在设置的插件管理页提供文件选择、预览、确认、进度和失败原因。安装、更新、重试、启停、卸载都通过同一包操作服务。核对 `OfficialCatalog[id]` 在列表、数据清理、设置路由、备份和凭据中的每个调用。外部包按自身 ID 分配数据和凭据，清理时验证归属。
- [ ] 由宿主创建 SDK 声明的布局、分组和控件，路由编辑、选择、点击、可见性和焦点。首次挂接读快照，后续按控件 ID 增量更新；序号断档重取快照，旧代次消息丢弃。刷新只更新变化控件，保留输入焦点和选区。
- [ ] 注册页面、紧凑入口、设置、命令和热键。快捷键冲突时显示原因、允许改键，并能从页面执行相同命令。验证按包的设置与凭据持久化，日志只含错误类别与诊断标识。
- [ ] 在交互式 Windows 桌面，用模板包验证从设置导入、打开页面、流式追加、两个面板实例、关闭再打开、禁用后入口撤回。将桌面测试入口约定为 `third-party-page`，在测试项目沿用现有 STA/Dispatcher 设置。

**验证**　`dotnet run --project tests/BrimDeck.IslandChecks -c Release -p:Platform=x64 -- third-party-page`。在一个面板内输入和选中文本，另一个面板的更新不改变它的内容或焦点。

## 任务 6　提交更新、保留旧版本和配置

**位置**　沿用任务 3 的外部包存储、任务 4 的会话适配器、任务 5 的桌面包操作入口。测试组 `update`。

- [ ] 从文件导入已安装 ID 时显示现有与候选版本、来源和本地信任提示。按包串行化更新/禁用/卸载，候选目录与旧目录分开。给设置迁移和凭据写入使用候选暂存，切换前保留可恢复的旧状态。
- [ ] 已启用包先撤回旧激活，私下验证候选的握手和声明注册。候选通过才发布新的贡献并提交有效版本；失败则恢复旧版本、旧设置和入口。已禁用包升级后仍禁用，到下一次启用验证成功再清理旧包。
- [ ] 把恢复点写入日志。分别在暂存后、旧实例停止后、候选验证后、提交后首次清理前中断；重新启动真实存储与运行时，断言只有一个可见版本，设置对应有效版本，已完成更新不会被重复执行。
- [ ] 测试 `1.0.0 → 1.1.0`、失败候选回退、用户取消、重复导入、更新时禁用、已禁用包更新后首次启动失败。逐项核对管理页版本、实际命令结果和磁盘记录。

**验证**　`dotnet run --project tests/BrimDeck.ThirdPartyTests -c Release -- update`。成功更新必须执行到新版代码；失败更新后必须实际再次执行旧版命令。

## 任务 7　交付 SDK 并封存宿主

**位置**　新增 `scripts/Publish-PluginSdk.ps1` 与 `tests/ThirdPartyAcceptance/Freeze-Host.ps1`。接入现有 `.github/workflows/ci.yml`、`.github/workflows/release.yml` 和 `scripts/Publish-Release.ps1` 的发行产物流。打包流程先在本地独立输出目录验证。

- [ ] SDK 发行包包含带版本的 NuGet 包、打包器、项目模板、协议文档以及离线引用示例。定义打包器命令 `brimpack pack --manifest <file> --payload <publish-dir> --out <file>`，给出一条可复制的调试路径：从管理页导入本地包，附加调试器到宿主启动的插件进程。
- [ ] 用正式打包流程生成 Windows x64 宿主与 SDK。将宿主发行文件的相对路径、长度、SHA-256，以及 SDK 版本、源码提交和 OS 版本写入验收目录，另存原始只读发行包。已有发行脚本会清理指定输出目录，使用本次新建的空目录。
- [ ] 为首次兼容版本归档一个模板插件二进制，后续协议兼容测试原样运行它。把 SDK 下载物加入正式发行附件生成逻辑。在用户可见的正式发布前，先用生成的同批附件走以下实验。

**拟建脚本的调用约定**（在宿主根目录的 PowerShell 中执行）：

```powershell
$runDir = [IO.Directory]::CreateTempSubdirectory('brimdeck-sdk-acceptance-').FullName
$version = [IO.Path]::GetFileNameWithoutExtension((Get-ChildItem releases/*.md |
    Where-Object BaseName -Match '^\d+\.\d+\.\d+$' |
    Sort-Object { [version]$_.BaseName } -Descending | Select-Object -First 1).Name)
./scripts/Publish-Release.ps1 -Version $version -OutputDirectory "$runDir/release"
./scripts/Publish-PluginSdk.ps1 -OutputDirectory "$runDir/sdk"
./tests/ThirdPartyAcceptance/Freeze-Host.ps1 -ReleaseDirectory "$runDir/release" -Out "$runDir/baseline"
```

**验证**　交给作者的 SDK 附件可以独立还原模板、打包并运行。之后的作者与用户测试作业不调用宿主构建脚本。

## 任务 8　在独立项目中重写 Hy-MT2

**位置**　工作目录 `D:\Projects\hy-mt2-widget`。按该项目 `AGENTS.md` 和 `STRUCTURE.md`，新增模块放根目录，例如 `HyMt2.Plugin.csproj`、`Plugin.cs`、`TranslationPage.cs`、`TranslationClient.cs`、`OcrCapture.cs`、`ServiceDiscovery.cs` 和 `plugin.json`。在 `tests/` 建对应测试，更新 `STRUCTURE.md`。在插件 csproj 排除 `tests/**/*.cs` 的默认编译项。

- [ ] 使用任务 7 交付的 SDK 包创建项目，以本地 NuGet 源或公开发行源引用固定版本。依据 `translator.py`、`widget.py` 和既有测试整理语言、自动检测和提示词样例，先固定期望再重写。原项目有缺失的 `AUTO` 和流式调用签名差异，记录所采用的兼容行为。
- [ ] 重写手动连接、状态显示、用户发起的服务发现和流式翻译。用可控本地服务返回分段结果、401、延迟和断流。新输入取消旧请求并丢弃迟到的数据，停止时可复制已收到的译文。密钥按用户确认的端点使用。
- [ ] 用 SDK 创建展开页面：**左侧输入、右侧输出**，两栏分别换行和滚动。覆盖语言选择/互换、防抖、Ctrl+Enter、停止、复制、收起再展开、窄屏和高 DPI。设置支持端点、按包保存的凭据和两个热键。旧 Tk 窗口仅作交互参照。
- [ ] 用 Windows OCR 实现临时框选层。选区识别结果进入左栏并触发翻译。验证 Esc、空结果、缺语言包、左侧副屏负坐标和混合 DPI；框选期间禁用能释放窗口和热键。
- [ ] 先构建和归档 v1，再在插件源码中加入“复制成功后显示已复制”的可观察行为，以同一 ID 打出 v2。另产出只用于验收的更高版本，在握手时有意退出，供回滚测试。每个包从独立发布目录生成并记录摘要，包内排除本机 `config.json`、真实密钥和用户输入。

**作者机核对命令**（PowerShell；项目与工具由以上任务创建，`brimpack` 来自 SDK 附件）：

```powershell
dotnet run --project tests/HyMt2.PluginTests.csproj -c Release
dotnet publish HyMt2.Plugin.csproj -c Release -r win-x64 --self-contained true -o "$env:TEMP/hymt2-v1-payload"
brimpack pack --manifest plugin.json --payload "$env:TEMP/hymt2-v1-payload" --out "$env:TEMP/hymt2-v1.brimplugin"
```

v2 与失败样例在各自新的空目录重复打包。用户机所需输入为三个包、封存宿主、测试驱动及可用的翻译服务；业务验收无需 Python、.NET SDK 或 BrimDeck 主仓库。

## 任务 9　交付前黑盒验收

**位置**　完成任务 1 的 `tests/ThirdPartyAcceptance/Test-InstalledHost.ps1` 与预编译 UI 驱动。在独立 Windows 用户环境只操作真实 BrimDeck 窗口，驱动和证据放在安装目录之外。分别覆盖普通安装和便携版的包存储路径。

| 操作 | 通过依据 |
| --- | --- |
| 安装 v1，设置测试端点和目标语言，翻译并重启 | 一条插件记录，左栏输入、右栏至少两次增量后完成；停止和重新提交结果正确。重启保留设置。真实服务和 Windows OCR 各走一次，截图中不含私人原文。 |
| 在同一宿主导入 v2，点击复制 | 同一记录显示 v2，保留端点及语言，点击后出现 v2 专有反馈；无需修补、重新安装或重新编译宿主。 |
| 导入握手失败包，再执行翻译 | 管理页说明失败，v2 仍能执行并保留设置。禁用期间更新再启用也能恢复。 |
| 翻译中禁用、重新启用、框选中卸载 | 窗口、热键、进程和贡献全部回收，宿主响应，重启后状态正确。其他插件的设置和凭据不受影响。 |
| 比较发行文件 | 比对封存清单与当前宿主程序、内嵌索引所在程序集及所有官方包资源，得到零差异。记录实际使用的宿主和 SDK 版本、插件摘要、日志、UI 截图与失败重试结果。 |

拟建验收入口接收 `-HostPath`、`-Baseline`、`-PluginV1`、`-PluginV2`、`-BrokenUpdate`、`-EvidenceDirectory`。脚本在任何断言或文件比对失败时返回非零退出码。交互桌面、真实服务或 OCR 语言包短缺时，保留未验项目与具体环境条件；可控服务的自动化结果和真实桌面的验收结果分别记录。

**交付清单**　宿主发行物、可独立取得的 SDK 附件及使用文档、独立构建的 Hy-MT2 v1/v2、黑盒验收报告。只有同一份宿主从 v1 安装一直用到 v2 新行为生效，才勾选首版目标完成。
