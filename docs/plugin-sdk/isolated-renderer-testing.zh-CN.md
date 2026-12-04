# 渲染器隔离试用

使用交付目录中的 `renderer-ui-contract.json` 与 SHA256SUMS.txt 确认宿主、SDK、模板和证据属于同一次构建。这里的 alpha 测试构建和“计划完整验收”是两个不同的状态，以契约的 acceptance 字段为准。

将 Portable 或 Core ZIP 解压到新的空目录。宿主是 Windows x64 自包含程序，运行宿主无需安装 .NET SDK；编译作者示例需要 .NET SDK 10。Web 自定义视图另需 Microsoft Edge WebView2 Evergreen Runtime 158.0.4370.45 或更高版本。标准原生插件不启动 WebView Runtime。

用新的绝对路径作为测试数据目录：

```powershell
& 'D:/RendererTest/BrimDeck/BrimDeck.exe' --data-directory 'D:/RendererTest/profiles/renderer-case-01'
```

不要复用日常数据目录。同一路径对应同一个测试实例；换一个新路径即可同时运行另一个隔离实例。隔离实例不修改日常设置和开机启动注册。关闭该实例时使用其设置窗口中的“退出 BrimDeck”。

在“插件管理”导入交付的 `.brimplugin`，核对插件 ID、版本和权限后试用。原生 Counter 示例锁定 SDK 1.1.0；自定义 Studio 示例锁定 SDK 1.2.0。作者只引用 SDK NuGet，不引用宿主程序集。SDK 附件自带 brimpack、模板、API 参考及构建说明。

Studio v1/v2 由同一个独立业务程序构建，v2 只修改包版本、HTML 和 CSS。导入 v2 后界面应变化，而宿主 DLL 和业务 DLL 的摘要保持一致。清单、事件和状态桥接仍使用 protocol 1。

真实桌面验收入口位于 `tests/BrimDeck.IslandChecks`。`external-plugin-presentation-model` 是明确的离屏模型检查，不能替代 `external-plugin-presentation`、`custom-view-composition` 或 `custom-plugin-view` 的桌面结果。系统 DPI、IME 或桌面不可测的条目应保留为未验收，不能把 DOM 赋值或缩放图片记为通过。
