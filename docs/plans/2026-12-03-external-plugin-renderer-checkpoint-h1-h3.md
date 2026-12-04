# 通用插件渲染器检查点：H1—H3

2026-12-03。执行来源：[完整计划](2026-12-03-external-plugin-renderer-implementation.md)。基线提交 `8ed2a40cbf84189a92e29d05e8f76ee9fcdd6c06`，工作树包含执行前已有改动；没有回退或覆盖这些改动，也没有修改 Hy-MT2 项目。

## 完成边界

这是实现检查点，**阶段 A 未完成，完整计划未完成**。不得据此声明 `custom-webview-v1` 可用，也不得将这里的预览 SDK 当作已经完成 H5 发布的 SDK 1.1.0。

| 检查点 | 当前结果 | 剩余验收 |
| --- | --- | --- |
| H1 | 清单字段、特性门控、合法组合和边界校验已实现；公开 SDK 预览附件可独立还原构建；真实 SDK 1.0.0 二进制兼容检查通过。 | 正式版本及最低宿主组合由 H4—H5 验收锁定。 |
| H2 | tone / visible 增量与快照存储、实例隔离、旧代次丢弃、独立设置导航及所有权检查已实现；第三方测试通过。 | 缺段重取、重新挂接、停用期间设置请求的真实宿主覆盖尚需 H4。 |
| H3 | 行布局、分栏编辑器、图标角标、表单分区、密码显隐、快捷键录入、占位提示和原地主题更新已实现；真实 App.xaml 资源下的离屏 WPF 检查通过。 | 真实焦点、输入、滚动、系统 DPI 和外壳截图验收尚需 H4。 |
| H4 | 旧桌面流程已尝试；前 13 项通过，在前台焦点等待处超时。 | 通用插件桌面流程的正式 `external-plugin-presentation` 入口、真实截图和环境矩阵尚未交付。 |
| H5 | 仅生成本检查点的预览 NuGet 和独立构建样例。 | 正式 SDK 文档、打包器附件、可运行宿主发行物、版本组合和交接清单未交付。 |
| H6—H8 | 未实施。 | CompositionControl 实验、V1 生产能力、复杂插件验收与 SDK 1.2.0 均未完成。 |

## 已验证的契约

- wire protocol 保持 1。`declarative-ui-v2` 独立门控；未知特性继续拒绝。旧清单不填 `Layout` 时保留旧路径。
- `Layout`：`flow`、`split-editor`、`settings-form`。新增 `row`，继续限制 ID 唯一性、节点数和嵌套深度。
- `Variant`：`default` 适用于所有控件；`toolbar` / `trailing` / `field-row` 用于 row；`icon` 用于带 Icon 的 button；`icon-badge` 用于带 Icon、且只含一个 status/dot 的 group；`dot` 用于 status；`editor` 用于非秘密 input/output；`section` 用于 group；`hotkey` 用于非秘密、单行 input。
- `Icon` 支持计划列出的十个逻辑名称，适用于 button 或 icon-badge group；其他组合明确拒绝，避免静默忽略字段。默认图标按钮保留可见标签，`Variant=icon` 或 `LabelMode=accessible` 隐藏可见标签。
- `LabelMode`：visible / accessible；`Alignment`：start / end / stretch。Description 和 Placeholder 为可选文本。
- `PluginControlUpdate` 保留原四参数构造器，并增加 Tone、Visible；完整快照携带 `$enabled`、`$tones`、`$visible`。Tone 仅接受 neutral / positive / negative / muted。
- `ShowSettingsAsync` 通过 `show-settings` 请求打开本插件的 settings 贡献。会话校验所有权与 kind；桌面服务在 Dispatcher 内再次验证安装、启用和有效贡献，并检查生命周期取消。
- 设置页使用实际 SettingsPalette；面板使用所属 PanelLook。主题更新保持编辑器对象与状态。新增静态资源字典只包含宿主定义的 WPF 样式。

## 证据和复验

检查点目录：[`artifacts/renderer-checkpoint-20261203-231429`](../../artifacts/renderer-checkpoint-20261203-231429)。其中保留原始失败日志、最终通过日志、未通过的桌面日志、旧插件包、预览 SDK、独立作者项目、源码快照和 SHA-256 清单。

| 命令 / 证据 | 结果 |
| --- | --- |
| ThirdPartyTests `all` | 111 项通过，退出码 0。 |
| ThirdPartyTests `legacy-sdk <旧包>` | 4 项通过，退出码 0；确认包内实际 SDK 1.0.0，旧 SDK 拒绝新特性，旧插件仍可执行命令和返回快照。 |
| IslandChecks `external-plugin-presentation-model <目录>` | 455 条 PASS（含最终状态行），退出码 0；两个业务无关 ID，360 / 530 / 700 / 840 DIP，100% / 150% / 200% 离屏渲染比例；page 使用真实 PanelLook，settings 使用 SettingsPalette。 |
| `dotnet build src/BrimDeck/BrimDeck.csproj -c Release` | Release 构建通过；最终编译日志在证据目录。 |
| 预览 SDK 本地还原及独立作者构建 | 通过，0 警告、0 错误；只引用 NuGet 附件，并编译新增字段与设置导航 API。 |
| IslandChecks `third-party-page` | **退出码 1**；真实前台焦点等待超时。不能按通过计数。 |

默认 PATH 的 dotnet 是 .NET 8，首次基线运行因 NETSDK1045 失败。使用机器已有的 `%TEMP%/brimdeck-review-sdk-10.0.404/dotnet.exe` 后，SDK 基线 13 项通过。后续命令在单次进程中将该目录前置 PATH，没有更改系统环境配置。

revision 6 的六张冻结设计图已经打开对照。预览页面的浏览器启动和激活均遇到 `GetCursorPos` 访问拒绝；备用 Windows 控制能够枚举窗口，但激活时同样失败。旧桌面测试在等待真实前台窗口时超时。这是未通过的桌面门槛，不是完整 UI 验收结果。

`wpf-offscreen/` 下图片由 WPF RenderTargetBitmap 生成，文件名明确标记 offscreen。它们有助于检查结构、配色和尺寸，**不能代替真实桌面截图、系统 DPI、输入法、键盘焦点和透明浮层合成验收**。目录中的过渡图片也保留；最终图以 `offscreen-base-*` 和 `*-settings-light/dark-offscreen.png` 为准。

修复前已复现并保留失败证据：缺失 tone/visible 快照、非法图标组合、无效快捷键、长编辑器占位包装破坏滚动、密码配色、行末端对齐、默认图标操作丢失可见标签。代码复核发现的重要问题已处理，并复验。

## 后续检查点

1. 恢复可操作的交互桌面，先复跑旧 `third-party-page`，定位并通过前台焦点门槛。
2. 完成 H4 通用插件在真实 RegisteredPanelWindow / SettingsWindow 下的流式更新、缺段快照、实例隔离、焦点、选区、滚动、显隐和主题验证；拍摄冻结设计要求的截图，记录真实系统 DPI。
3. H4 通过后执行 H5：正式文档、版本与发布说明、全新发行目录、可运行宿主、SDK 1.1.0 / 打包器 / 示例、实际最低宿主版本和摘要。
4. 按 H6 门槛验证 WebView2 CompositionControl。通过后才实施并发布 H7—H8；不得先声明 V1 支持。

本检查点的 `renderer-ui-contract.json` 将 H1 / V1 的 `available` 均设为 false，避免未完成验收的附件被插件计划误当作正式交付。
