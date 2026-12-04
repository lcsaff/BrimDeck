# BrimDeck 通用插件渲染器执行计划

> **For Claude:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** 为独立进程插件提供标准声明式界面和插件自定义视图两条通道，先交付 Hy-MT2 所需原生能力，再交付复杂布局／动画的通用承载能力。

**Architecture:** 标准通道由宿主渲染原生控件；自定义通道由插件提供完整布局、绘制、动画与交互，宿主只承载内容区域并管理公共上下文。保持独立业务进程和 wire protocol 1，分别以 `declarative-ui-v2`、`custom-webview-v1` 门控；旧插件保留缺省行为。本计划只在宿主项目实施，不修改 Hy-MT2 插件业务代码。

**Tech Stack:** C#、.NET 10、WPF、BrimDeck.PluginSdk、命名管道、WebView2（自定义通道）、插件本地 HTML/CSS/JavaScript、PowerShell、Windows UI Automation。

---

## 1. 范围、依赖与交付边界

- 工作目录：`D:/Projects/BrimDeck`。本文件记录执行要求；当前实现、产物与未完成验收见 [2026-12-04 交付记录](2026-12-04-external-plugin-renderer-handoff.md)。实现已交付，完整计划仍受真实高 DPI 和交互预览流程限制，不能将本计划文本当成通过证据。
- 配套计划：[Hy-MT2 插件执行计划](../../../hy-mt2-widget/docs/plans/2026-12-03-hymt2-plugin-ui-implementation.md)。插件侧只消费本计划交付的 SDK 和宿主。
- 宿主可以用通用示例插件独立验收，不以真实 Hy-MT2 翻译服务在线为完成前提。
- 本次修订采用用户确认的边界：**插件负责其内容区域内的界面与动画，宿主管理外壳、导航、展开收起和资源回收。** 插件界面不能长期被有限控件模板限制。
- 两个交付阶段：A 为 H1—H5 的声明式能力，目标 SDK 1.1.0；B 为 H6—H8 的自定义 Web 视图，目标 SDK 1.2.0。A 验收后即可交付 Hy-MT2 使用；B 仍是本计划的正式任务，不是只写一个尚不能使用的扩展点。实际发行版本若需调整，在交接文件中明确，不能对尚未验收的特性宣称支持。
- 不修改 `D:/Projects/hy-mt2-widget` 下的产品源码；不把 Hy-MT2 编入官方内置插件；不在渲染器中匹配 `hymt2`、语言名称或业务状态中文文案。
- 不处理其他项目工作、旧合并或与本任务无关的功能。执行前重新读取适用的项目说明并检查当前差异；不能覆盖他人的未提交修改。
- 规划初期曾观察到宿主合并冲突；本次拆分时 `git diff --name-only --diff-filter=U` 输出为空。它只说明当前未合并条目已清空，**不代表构建或测试已通过**。

执行前运行：

```powershell
Set-Location D:/Projects/BrimDeck
git status --short
git diff --name-only --diff-filter=U
dotnet run --project tests/BrimDeck.ThirdPartyTests/BrimDeck.ThirdPartyTests.csproj -c Release -- sdk
```

若有冲突或基线失败，先记录并协调；不通过回退／覆盖现有工作解决。需要隔离时复用合适工作树，或通过工作树工具从已确认基线建立 `codex/` 分支。

## 2. 必须参考的当前界面设计

设计基准为 **2026-12-03、revision 6**，包含最后确认的“连接失败文字放在右侧输出框”。设计附件已冻结在配套插件项目，不能参考早期版本代替它：

- [交互预览](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/preview.html)
- [原始设计片段](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/reference.fragment.html)／[SHA-256 摘要](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/baseline.json)
- [展开面板·浅色](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/expanded-light.png)／[深色](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/expanded-dark.png)／[紧凑深色](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/expanded-compact-dark.png)
- [输出框内失败提醒](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/connection-error-light.png)
- [设置页·浅色](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/settings-light.png)／[深色](../../../hy-mt2-widget/docs/design/hymt2-ui-2026-12-03/settings-dark.png)

**实施前必须打开预览和截图，实施后必须拍摄真实 WPF 界面逐项对照。** Hy-MT2 本次使用原生声明式通道，预览 HTML 仅作参考，不直接嵌入产品；这个选择不限制其他插件使用下述自定义 Web 视图。预览外面的主题、尺寸、状态切换栏不进入产品。

宿主需要支持的呈现结果：

1. 一体化工具栏＋左右等宽连续文本区；无嵌套大表单边框、底部操作栏或额外状态行。
2. 左侧图标、源语言、互换、目标语言；约 5 DIP 的状态点叠在左侧图标右上角，不占独立列。
3. 右侧图标按钮顺序由清单决定，可呈现“复制 → 截图翻译 → 设置”；截图图形为 `scan-text` 语义的取景框＋文字。
4. 同一只读输出控件既能显示译文，也能显示次级色错误文本。错误内容由插件提供，宿主不拼接翻译业务文案。
5. 设置表单支持分区标题、对齐标签、说明、密码显隐、组合键样式输入、发现结果的按需显示。
6. 展开页使用实际 `PanelLook`，设置页使用实际 `SettingsPalette`，避免两种主题上下文混淆。

尺寸参照：标准内容宽约 700 DIP，紧凑 530、宽版 840；标准顶栏约 51 DIP、文本区约 182 DIP、正文约 14 DIP、约 1.8 倍行距、外圆角约 22 DIP。适配宿主真实外壳，不再绘制一层重复外壳。窄宽度仍保持左右文本区，必要时工具按钮与语言栏分两行，不能缩小字体掩盖溢出。

### 2.1 两条界面通道与职责

| 通道 | 插件负责 | 宿主负责 |
| --- | --- | --- |
| 标准声明式 | 控件声明、布局组合、业务状态与操作 | 原生控件、通用主题、输入／焦点及布局实现。 |
| 自定义 Web 视图 | 包内 HTML/CSS/JS、DOM／Canvas／SVG、自定义图标、响应式布局和内容区动画 | WebView 承载、内容边界、公共上下文、消息路由、可见性与故障恢复。 |

复杂插件选择自定义通道后，不需要宿主为它专门增加某个动画或布局模板。宿主提供尺寸和上下文，插件在该区域内自行实现；页面间转场、整个岛的展开收起、窗口位置和全局导航仍由宿主管理。插件可提出首选尺寸，但不能无限扩大窗口或越过宿主裁剪边界。

自定义通道首个实现路线为 **WebView2 加载包内资源**。原生 WPF 自定义控件有不同的进程／合成约束：已有 `IDesktopViewFactory` 是内置视图的进程内适配器，不能直接当作独立进程插件的公开接口。将任意插件 WPF 程序集加载进宿主会改变故障隔离边界；本计划不以此偷换当前架构。需要原生专用窗口时，插件可在自己的进程创建窗口，但这不等于支持在面板中任意嵌入 WPF 视图。

自定义承载能力仍有限制；缺少所需特性、Runtime 或合成能力时明确报告不支持及原因，不静默降级成表单，不承诺支持未验收的原生嵌入方式。

## 3. 双方接口约定：H1 标准界面与 V1 自定义视图

**本节是两份计划的接口权威定义。** H1 对应 3.1—3.3 的标准声明式接口；3.4 的 V1 是单独的自定义视图接口。SDK、示例清单及配套插件计划使用所声明的特性；变更时同步本节、SDK 文档和相关计划，不能两边各自发明名称。

目标 SDK 版本 **1.1.0**；wire protocol 仍为 **1**；特性名 **`declarative-ui-v2`**。这是规划目标，不表示该版本已经发布。

### 3.1 清单

| 范围／字段 | 约定 |
| --- | --- |
| `PluginManifest.RequiredFeatures` | 新清单声明 `declarative-ui-v2`；新版识别已实现特性，未知特性仍拒绝；旧宿主明确拒绝不支持的新插件。 |
| `PluginContribution.Layout` | 可选：`flow`（缺省旧行为）、`split-editor`、`settings-form`。 |
| `PluginControl.Kind` | 保留现有种类，增加通用 `row` 容器；沿用节点数量、ID 和嵌套深度限制。 |
| `PluginControl.Variant` | 可选：`default`、`toolbar`、`trailing`、`icon`、`icon-badge`、`dot`、`editor`、`section`、`field-row`、`hotkey`；校验组合是否合法。 |
| `PluginControl.Icon` | 宿主允许列表中的逻辑图标名称；首批包括 `languages`、`arrow-right-left`、`copy`、`scan-text`、`settings-2`、`eye`、`eye-off`、`radar`、`plug-zap`、`shield-check`。 |
| `PluginControl.LabelMode` | `visible`（缺省）或 `accessible`；后者保留辅助名称，省略额外可见标签行。 |
| `PluginControl.Description`／`Placeholder` | 可选说明／空文本提示；密码内容不能成为普通状态或说明。 |
| `PluginControl.Alignment` | 可选：`start`、`end`、`stretch`，服务于通用行布局。 |

**本表仅定义标准声明式通道。** 该通道使用宿主原生控件和本地图标映射，不在宿主主进程直接解析任意插件 XAML 或执行插件脚本；它不是整个插件系统的 UI 能力上限。选择自定义通道的插件可以在包内自行提供脚本、样式、SVG／Canvas 和图标，由视图 Runtime 在内容区域内运行，不受此处的控件／图标枚举限制。

`icon-badge` 组容纳图标及其 `dot` 状态子控件；`trailing` 操作组贴工具栏末端。`Label` 继续承担辅助名称。图标按钮收到 `Value` 更新时可更新提示／辅助名称，但不得把固定图形替换成一行状态文字。

### 3.2 增量、快照和默认值

保持旧构造器签名，新增可选属性：

```csharp
public sealed record PluginControlUpdate(
    string Id, string? Value = null, bool Append = false, bool? Enabled = null)
{
    public string? Tone { get; init; }
    public bool? Visible { get; init; }
}
```

- `Tone`：`neutral`、`positive`、`negative`、`muted`。颜色由当前主题决定；状态的 `Value` 可作为辅助名称，不以中文内容判断颜色。
- `Visible`：true／false；缺省可见。`Enabled` 缺省沿用当前行为，tone 缺省 neutral。
- `PluginContext.PageState` 记录这些属性，完整快照增加 `$tones`、`$visible`；增量、快照、缺段重取和重新挂接效果必须相同。
- 保留 generation／sequence 的过期丢弃、顺序合并、消息上限和页面实例隔离。主题更新不改变业务请求，不重建编辑框。

### 3.3 打开本插件设置

公开 SDK 增加：

```csharp
public Task ShowSettingsAsync(string contributionId,
    CancellationToken cancellation = default)
    => _request("show-settings", new JsonObject { ["id"] = contributionId }, cancellation);
```

宿主服务在 UI Dispatcher 上验证请求插件仍安装、贡献属于该插件、kind 为 `settings`，再调用现有 `ShowPluginSettings`。跨插件贡献、page 贡献、已卸载／停用的过期请求应被拒绝。不要把 settings ID 交给旧的 `show-page`。

### 3.4 自定义视图契约 V1（阶段 B）

目标特性 **`custom-webview-v1`**、SDK 目标 **1.2.0**，wire protocol 仍为 1。它与 `declarative-ui-v2` 独立声明，同一插件可让 page 使用自定义视图、settings 使用标准表单。

贡献仍为 `page`／`settings`，新增可选的 View 描述；无 View 或 Type 为 `declarative` 保持标准行为。示例：

```json
{
  "kind": "page",
  "id": "example.studio.page",
  "title": "Studio",
  "view": { "type": "web", "entry": "ui/index.html", "bridgeVersion": 1 }
}
```

清单的 `requiredFeatures` 必须包含实际使用的通道特性。Web 贡献不同时携带非空 Controls／声明式 Layout；未知 View.Type、BridgeVersion、越界或不存在的 Entry 应明确拒绝。入口和资源纳入包文件清单、大小与摘要验证；现有私密配置排除规则继续有效。加载当前包版本内的资源，不把插件目录或其他插件文件作为任意公共文件源。

V1 的可选尺寸提示为 `View.PreferredWidth`（320—1200 DIP）和 `View.PreferredHeight`（160—900 DIP）；缺省 Web 浮层为 760×400 DIP，包含宿主导航。宿主按工作区限制，设置外壳可忽略提示，插件始终按实际 context 尺寸布局。最终销毁发送 `closed` 生命周期事件，并移除 SDK 快照；隐藏和重载不销毁实例。

桥接采用结构化消息，不暴露宿主 WPF 对象：

- Web SDK 提供 `brimView.sendEvent(name, payload)`、`onState(listener)`、`onContext(listener)`；业务事件发给本插件独立进程，由插件决定处理并回传 JSON 状态。
- 作者端 SDK 增加 `PluginBase.ViewAsync(PluginViewEvent, CancellationToken)` 与 `PluginContext.UpdateViewAsync(instance, generation, JsonNode state)`。视图事件包含贡献、实例、事件名、载荷和 generation，实例／激活归属由宿主绑定，不信任页面自己指定其他插件的目标。
- wire 扩展使用 `view-event`、`view-snapshot`、`view-state`；每实例保存最近完整 JSON 状态和 sequence，新快照、增量或重载采用一致顺序。V1 先使用完整状态替换，不引入无限制 DOM 操作指令。
- context 含可用区域的 DIP 尺寸、DPI、主题颜色／字体、语言、可见性、焦点与 reduced-motion 偏好；实际大小与主题改变时通知，插件决定内部布局。输入法、Tab／Esc、复制等明确分配给页面或宿主，不允许宿主和页面同时消费同一操作。
- 保留有界消息、过期激活丢弃和多实例隔离。JS 通过公开桥接与本插件业务协作，不能调用任意宿主内部方法。这个约束不表示原有本机业务进程被改造成完整沙箱。

承载首先验证 `WebView2CompositionControl`，并与现有透明 WPF 浮层、裁剪、转场和输入机制集成。普通 WPF WebView2 的 HWND 层叠不能当成透明浮层的默认解决方案；是否能满足当前宿主必须由 H6 的真实试验证明。

只在实际使用 Web 贡献时初始化 Runtime／视图；标准插件不能因此启动浏览器进程或增加后台常驻视图。每插件视图数据和会话状态按现有插件数据作用域隔离；默认不将文档内容写入持久存储。停用／卸载使桥接失效并释放本视图资源，不误杀共享 Runtime 中其他活跃视图。

页面离屏时通知并执行暂停／降频策略，隐藏后不能继续无限运行可见态动画。重载从业务快照恢复；插件可提供临时视图状态供保留滚动和交互位置。Runtime 缺失、视图进程故障等显示明确、可恢复的承载错误；不把它伪装成业务接口失败或默默切回标准界面。

技术依据（实施时按所选稳定 SDK／Runtime 版本复核）：[WPF 中的 WebView2 与 CompositionControl](https://learn.microsoft.com/en-us/microsoft-edge/webview2/platforms/wpf)、[加载本地内容](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/working-with-local-content)、[WebView2 消息与宿主对象边界](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security)。这些文档支撑承载选择，不代表已在本项目验证。

## 4. 分步任务

每个行为改动先增加有意义的失败用例、确认失败原因，再实现并复验；纯颜色和间距用真实截图检查，不写镜像式测试。只提交本任务文件。

阶段 A 为 H1—H5，完成后允许交付当前 Hy-MT2 试用所需的宿主与 SDK 1.1.0。阶段 B 为 H6—H8，补齐自定义 Web 视图并发布 SDK 1.2.0；B 不阻塞仅使用 H1 的插件。**宿主完整计划只有 A、B 均完成才算完成**，阶段 A 不得提前宣称具备任意插件自定义界面能力。

### H1：验证清单与版本兼容契约

**修改：**`src/BrimDeck.PluginSdk/PluginManifest.cs`、`src/BrimDeck.PluginSdk/BrimDeck.PluginSdk.csproj`、`tests/BrimDeck.ThirdPartyTests/Program.cs`。

**新增：**`tests/BrimDeck.ThirdPartyTests/PresentationChecks.cs`，注册 `presentation` 检查组。

1. 测试旧最小清单缺省不变、H1 新字段序列化往返、特性接受、未知特性拒绝。
2. 测试非法图标／变体／组合、重复 ID、过深 row 和过多节点仍拒绝。
3. 实现字段、允许列表和可选特性门控，SDK 版本设为目标版本。
4. 保留真正由 SDK 1.0.0 编译的兼容包；不能用新 DLL 重生成后冒充旧二进制兼容证据。

```powershell
Set-Location D:/Projects/BrimDeck
dotnet run --project tests/BrimDeck.ThirdPartyTests/BrimDeck.ThirdPartyTests.csproj -c Release -- sdk
# 新增组，接入后运行：
dotnet run --project tests/BrimDeck.ThirdPartyTests/BrimDeck.ThirdPartyTests.csproj -c Release -- presentation
```

### H2：实现动态呈现状态和设置导航

**修改：**`src/BrimDeck.PluginSdk/PluginProcess.cs`、`src/BrimDeck/App.ExternalPlugins.cs`、上述呈现测试文件；按需扩展 `tests/ExternalWorkerFixture/Program.cs` 和第三方运行时检查。

1. 添加 tone／visible 的增量与快照一致性测试，包括缺段重取、实例隔离、旧代次晚到。
2. 实现 `$tones`、`$visible` 存储与快照；保留旧构造器及原有 `$enabled`。
3. 实现 `ShowSettingsAsync` 与所有权检查，验证本插件成功、其他插件和错误 kind 被拒绝。
4. 复验 SDK／运行时检查，确认生命周期取消和旧插件不回归。

### H3：实现 WPF 通用呈现与主题上下文

**修改：**`src/BrimDeck/ExternalPluginPage.cs`、`src/BrimDeck/RegistrationViews.cs`。

**新增：**`src/BrimDeck/ExternalPluginPage.Presentation.cs`、`src/BrimDeck/ExternalPluginPage.Layout.cs`。

1. 给 `ExternalPluginPage` 接入面板／设置上下文；保留旧调用兼容路径或同步所有调用方。
2. 实现 H1 的行、末端工具组、图标角标、分栏编辑器、分区和表单行。连续文本区替代旧的逐控件标签堆叠。
3. 创建本地矢量图标、紧凑下拉框、密码显隐与图标按钮样式；保持清楚的辅助名称和键盘焦点。
4. 扩展 `SetValue`、`ApplySnapshot`、`ReceiveStateAsync`，支持新呈现元素和 tone／visible，而不是只给 TextBlock 改值。
5. 处理尺寸分配与双栏独立滚动，移除对旧固定最小／最大高度的依赖；窄宽度换行工具区。
6. 主题更新只改资源和布局；保留输入框对象、文本、选区、焦点与输出滚动位置。

### H4：用通用夹具完成原生桌面验收

**新增：**`tests/BrimDeck.IslandChecks/ExternalPluginPresentationChecks.cs`。

**修改：**`tests/BrimDeck.IslandChecks/Program.cs`，注册待新增入口：

```text
external-plugin-presentation <证据输出目录>
```

1. 用通用测试插件声明设计结构、模拟流式值、错误文字、tone、visible 和设置页；此处不连接真实 Hy-MT2，不复制其业务客户端。
2. 用两个不同插件 ID 运行同一布局，证明生产渲染器无业务 ID 特判。
3. 断言角标尺寸和位置、按钮声明顺序、只读输出、两个编辑器等宽、无空状态行占位。
4. 断言增量期间焦点、选区、滚动和实例隔离；主题、显隐和重取快照后值与颜色保持。
5. 拍摄标准深浅色、紧凑、输出错误、设置深浅色图；补测最窄支持宽度及 100%／150%／200% DPI。
6. 执行旧 `third-party-page` 检查。它依赖旧包和 `.artifacts/third-party-consumer-path.txt`，按已有第三方验收流程准备夹具。

```powershell
Set-Location D:/Projects/BrimDeck
dotnet build src/BrimDeck/BrimDeck.csproj -c Release
dotnet run --project tests/BrimDeck.ThirdPartyTests/BrimDeck.ThirdPartyTests.csproj -c Release -- all
dotnet run --project tests/BrimDeck.IslandChecks/BrimDeck.IslandChecks.csproj -c Release -- third-party-page
# 待新增入口完成后：
dotnet run --project tests/BrimDeck.IslandChecks/BrimDeck.IslandChecks.csproj -c Release -- external-plugin-presentation D:/Projects/BrimDeck/artifacts/renderer-ui-evidence
```

### H5：发布宿主、SDK 和供插件侧使用的交接材料

**修改：**`docs/plugin-sdk/v1.md`、现有 API 参考及其生成源、`scripts/Publish-PluginSdk.ps1`、`templates/third-party-plugin/Counter.csproj`（如模板依赖需更新）。

1. 记录 H1 的字段类型、合法组合、缺省值、快照规则、设置导航和旧宿主拒绝语义。
2. 发布 SDK 1.1.0 的 NuGet、DLL、打包器和示例；模板必须能仅凭发布附件独立还原和构建。
3. 按既有宿主发布流程产出可运行测试宿主，明确最低支持版本、提交号及其与 SDK 的组合，不只交付源码。
4. 编写隔离测试实例的启动／配置说明，沿用现有 portable profile 或独立测试用户流程；不要求插件作者引用宿主项目。
5. 生成交接摘要和校验值。输出目录新建，不覆盖已有发行目录。

```powershell
Set-Location D:/Projects/BrimDeck
./scripts/Publish-PluginSdk.ps1 -OutputDirectory D:/Projects/BrimDeck/artifacts/renderer-ui-sdk-1.1.0
```

宿主发行继续遵从 `scripts/Publish-Release.ps1` 的版本与发布说明要求。不要在未知已有内容的输出目录试运行发行脚本。

### H6：验证透明浮层中的自定义承载与性能基线

**拟新增：**`tests/BrimDeck.IslandChecks/CustomViewCompositionChecks.cs`，接入 `tests/BrimDeck.IslandChecks/Program.cs` 的待新增 `custom-view-composition <证据目录>` 入口。

**拟修改：**`src/BrimDeck/BrimDeck.csproj`，选择并锁定含 CompositionControl 的稳定 WebView2 SDK；具体版本在执行时查证，不在计划中虚构已安装版本。

1. 先在真实 `RegisteredPanelWindow`（当前 `AllowsTransparency = true`）中建立最小离线页面，包含拖拽重排、弹出层、CSS 位移与 Canvas 动画。
2. 试验圆角裁剪、透明边界、宿主层叠覆盖、页切换和展开／收起动画；补测输入法、Tab／Esc、滚轮、高 DPI、多实例和截图可见性。
3. 检查页面关闭、隐藏和崩溃对宿主及其他页面的影响。记录首次打开、空闲、动画中、隐藏后的 CPU／内存和资源回收情况；与未使用 Web 视图的基线分别记录。
4. 给出明确的采用结论和 Runtime 分发前提。不通过时定位合成／输入问题并更换可行承载实现，不可直接用 `HwndHost` 掩盖或破坏原有浮层行为。若确需改变外壳或进程隔离边界，先提交具体差异说明，不能自行改变已确认职责。

**门槛：**H6 通过才将 Web 承载整合成生产能力；只创建 SDK 空接口不算通过。

### H7：实现 V1 契约、视图容器和消息桥接

**修改：**`src/BrimDeck.PluginSdk/PluginManifest.cs`、`PluginProcess.cs`、`BrimDeck.PluginSdk.csproj`、`src/BrimDeck.PluginHost/ExternalPluginSession.cs`、`src/BrimDeck/RegistrationViews.cs`；按需调整 `RegisteredPanelWindow.Presentation.cs` 中只识别 ExternalPluginPage 的视图保留／回收逻辑。

**新增：**`src/BrimDeck/ExternalPluginWebView.cs`、`ExternalPluginWebView.Bridge.cs`、`src/BrimDeck.PluginSdk/PluginView.cs`、`tests/BrimDeck.ThirdPartyTests/CustomViewChecks.cs`，注册待新增检查组 `custom-view`。

1. 先测试 View 字段、包入口、特性及版本组合；测试跨实例消息、旧激活、非法载荷、缺段快照和消息上限。
2. 按 3.4 实现包内本地资源加载和独立业务事件／状态通道。随公开 SDK 交付 Web 桥接库及类型说明，不让作者自行拼宿主内部协议。
3. 在同一个通用贡献入口按 View.Type 选择标准页或 Web 页；动态可见性、导航、聚焦、主题和回收使用共同生命周期语义，避免新通道绕开已有宿主输入／页面保留机制。
4. 实现 Runtime 缺失／崩溃反馈、重载快照、隐藏暂停和释放；不影响仍活跃的其他插件或标准页面。
5. 验证默认标准插件完全不初始化 WebView Runtime；API Key 和业务文本不进入宿主调试日志。

### H8：用独立复杂界面插件验收并完成阶段 B 交付

**新增：**`templates/custom-webview-plugin/`（独立作者示例）、`tests/BrimDeck.IslandChecks/CustomPluginViewChecks.cs`，接入待新增入口 `custom-plugin-view <证据目录>`。

**修改：**`scripts/Publish-PluginSdk.ps1`、`docs/plugin-sdk/v1.md` 及相关 API 参考，增加 SDK 1.2.0 的 Web 桥接／模板与 V1 文档；保留阶段 A 的 H1 附件与兼容证据。

1. 示例由插件自己的本地 HTML/CSS/JS 实现复杂布局、SVG／Canvas 图形、连续动画和交互；业务进程通过 V1 提供状态，不引用宿主项目。
2. 在已经封存的宿主上安装示例的 v1／v2，只改变插件内布局／动画资源即可看到变化，**宿主二进制不变**；记录两次宿主摘要相同作为扩展能力证据。
3. 验证标准 page＋Web settings 和 Web page＋标准 settings 的组合、两插件同时运行、主题／DPI／尺寸改变、输入法、无障碍名称、reduced-motion、隐藏与重新挂接、视图崩溃／恢复和停用清理。
4. 全量回归阶段 A 与旧 SDK 插件。复杂视图尚不能通过时，交接材料只声明阶段 A，不能勾选阶段 B 完成。
5. 发布实际具备 V1 的宿主、公开 SDK／桥接库、模板、Runtime 安装／缺失处理说明、结果与校验值。原生 WPF 任意内嵌仍不声明为支持能力。

```powershell
Set-Location D:/Projects/BrimDeck
# 以下均为本阶段新增入口，完成对应实现后运行：
dotnet run --project tests/BrimDeck.IslandChecks/BrimDeck.IslandChecks.csproj -c Release -- custom-view-composition D:/Projects/BrimDeck/artifacts/custom-view-composition
dotnet run --project tests/BrimDeck.ThirdPartyTests/BrimDeck.ThirdPartyTests.csproj -c Release -- custom-view
dotnet run --project tests/BrimDeck.IslandChecks/BrimDeck.IslandChecks.csproj -c Release -- custom-plugin-view D:/Projects/BrimDeck/artifacts/custom-view-evidence
./scripts/Publish-PluginSdk.ps1 -OutputDirectory D:/Projects/BrimDeck/artifacts/custom-view-sdk-1.2.0
```

## 5. 交付给插件计划的清单

| 交付物 | 必含内容 |
| --- | --- |
| 可运行测试宿主 | BrimDeck 可执行文件及实际运行所需依赖／插件；版本与启动说明。 |
| `sdk/` 附件 | `nuget/BrimDeck.PluginSdk.1.1.0.nupkg`、`brimpack/brimpack.exe`、公开文档、独立构建示例。 |
| `renderer-ui-contract.json` | 阶段 A 保留 `contractRevision: H1`；按特性记录 H1／V1、available、SDK／最低宿主版本、协议 1、提交号、实际路径与摘要。阶段 B 发布再标记 V1 可用，不能预先宣称完成。实现阶段生成。 |
| 测试证据 | 命令、退出码、通用夹具结果、旧包兼容、真实 WPF 截图、未覆盖环境。 |
| SHA-256 清单 | 宿主、SDK、打包器和交接材料的摘要。 |

插件侧可以提前编写与 SDK 无关的页面状态测试，但只有收到并核验以上交付后，才能执行新清单编译、原生集成和安装试用。

阶段 B 另交付 SDK 1.2.0 的 NuGet／桥接库／自定义模板、Runtime 前提和复杂视图测试证据。只要求 H1 的 Hy-MT2 可继续使用阶段 A 的固定 SDK 附件；若改用更高 SDK，锁定实际版本并复验，不自动添加 V1 必需特性。

## 6. 完成标准

- [x] H1 契约、独立 SDK 与兼容测试有证据；未知特性仍拒绝。
- [x] 通用示例实现确认稿的结构、角标、按钮、设置表单和主题，无 Hy-MT2 特判。
- [x] 快照／增量、显隐／主题切换不丢状态，不重建正在编辑的业务页。
- [ ] 真实 WPF 截图对照设计验收；DPI 或桌面不可测时明确记为未验收。
- [x] 可运行宿主与 SDK 已交付，交接文件可让插件侧独立构建。
- [ ] 自定义 Web 视图完成 H6—H8：复杂布局／动画由插件包自行实现；只更新示例插件即可变化，宿主摘要不变。
- [x] 标准插件不启动 WebView Runtime；自定义视图的输入、裁剪、透明浮层、隐藏／崩溃／回收有真实验证（96 DPI；不代表 H6 高 DPI 门槛通过）。
- [x] H1／V1 支持状态和 Runtime 前提明确，未实现的原生内嵌不冒充已支持。

2026-12-04 最终状态：以上未勾选项保留为未完成。真实 96 DPI 原生与独立复杂插件检查通过，但远程会话禁止修改显示缩放，144／192 DPI 未验收；`file://` 交互预览被浏览器工具安全拒绝，已读 HTML／六张冻结 PNG 并完成实拍对照，未假称预览运行成功。阶段 A、阶段 B 和完整计划均不宣称完整验收。

阶段 A 完成表示“当前 Hy-MT2 所需原生能力可交付”；阶段 A＋B 完成才表示“标准界面与插件自定义视图双通道均可用”。两者均不等于新版 Hy-MT2 插件已实现或已经打包。
