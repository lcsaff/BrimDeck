# 2026-12-03 dev 体验还原与发布验收

当前状态：R11 在会话恢复后全部 14 场景通过，但实际性能采样又发现无需求时媒体仍监听，不能作为最终交付。该差异已修复，R12 发布物已生成并正在重新验收。实体交互单列；不能将受控 WPF 检查当作实体操作完成。

## R12：采样中发现的媒体需求偏差

同一性能样本在改造前记录 `Media=0`，R11 六次均记录 `Media=1`。上游 dev 的 `App.StartMedia` 以所有显示方案的 `MediaWanted` 为先决条件；迁入插件的 `NeedsTrackNotices` 原先只检查换曲提示开关，导致所有音乐呈现关闭时仍启动监听。

R12 在插件内部恢复此条件，不改变宿主结构。保留跨屏原语义：媒体需求与换曲提示可以来自不同的显示中方案；指示条本身不显示换曲提示，可能显示播放进度的窗口规则仍能要求媒体服务。真实失败见 [music-demand-red.log](../../../artifacts/music-demand-red.log)，修正后 [九项需求检查](../../../artifacts/music-demand-green.log) 与 [15 项设置检查](../../../artifacts/music-settings-r12.log) 通过。R11 的六轮记录保留于 [性能目录](../../../artifacts/dev-restored-r11-performance)，不得当作 R12 结果。

R12 目录：[dev-restored-20261203-r12](../../../artifacts/dev-restored-20261203-r12)。宿主 SHA-256 `1BB94204E07C0CDBFA5F4B609DFD53BB4B40E89523EE04A958C093CCD996CBDD`；[18 项摘要和更新清单](../../../artifacts/dev-restored-r12-hashes.json) 已复算一致。[最终 14 场景](../../../artifacts/dev-restored-r12-acceptance.json) 全部通过。[无人值守独立 ZIP 复验](../../../artifacts/dev-restored-r12-zips-final.log) 退出 0，覆盖新配置、旧备份、升级、回滚、13 包逐一启停、两种卸载重装及新进程启动。隔离预览已提供给用户核验，尚未收到实体确认；为避免影响性能采样，已验证进程命令行后结束自建的预览工作进程，再单独运行上述完整 ZIP 验收，未结束用户的正式程序。修正后的性能采样正在进行。下面的 R11 记录作为历史证据保留。

## 基线与结构

上游 dev 固定在 `6b1be599e3efeebb5e118776fc222e85acba9e93`。原版以独立数据和禁用自动更新／启动注册的诊断配置运行，参考图位于 [dev-reference-6b1be599](../../../artifacts/dev-reference-6b1be599/upstream-render-metadata.json)。截图取实际 WPF 视觉树，不含桌面合成器、实体指针和未单独捕获的弹窗 HWND。

生产源码位于 `D:/Projects/BrimDeck`，上游参考位于单独的只读用途 worktree。保持核心和 13 个独立插件；业务控件、原生适配和私有依赖留在插件中，宿主仅增加通用布局、输入、通知标记、可选联动、显示策略和视图状态传递契约。未提交、合并或推送用户工作区。

旧版效果不一致的具体原因是简化视图替代了原界面、指针与窗口生命周期没有整体迁回、公共设置只读了插件自身配置，以及早期验收侧重控件存在和包生命周期。此前“完成”的结论不成立。本轮恢复原实现并补充真实隔离宿主、丰富业务数据、跨页和跨方案检查。

## 已迁回与修复

| 范围 | 当前实现与验证边界 |
|---|---|
| 刘海、胶囊、指示条 | 原版指针状态机、悬停与移出、探出、点击起点门控、四边握柄及收起／展开调整、独立宽高／圆角／肩部／内容层过渡。无收起按钮。WPF 供给样本检查通过；系统指针实操另列。 |
| 设置与主题 | 原版外框、卡片、分组、原弹窗、重置与方案作用域；25 旧路由。依总体方案保留核心在前和独立插件管理入口。主题的图库／编辑器／真实面板预览和私有草稿状态保留。 |
| 中转与同步 | 原完整列表、分类、搜索、编辑、菜单、拖放、原三个同步卡片及弹窗。保留页状态与未保存草稿，退休实例释放计时器，跨方案和插件重新激活不泄漏。 |
| 音乐、用量、监控、设备 | 原布局、歌词、封面、手势、换曲独立提示；原来源详情、私有 AvalonEdit、ModelDetails 与额度标记；存储活动／速率、设备规则及原生适配。公共动画、字体、主题和内存策略传至真实业务视图。 |
| 通知、Agent、Mail | 原通知焦点、可选择正文、历史懒加载、搜索动画／IME 实例、匹配高亮、聊天草稿、问答、验证码遮挡与剪贴板排除标记、Agent 会话和原图标。同步／Mail／Agent 帮助链接恢复原版颜色，仅悬停或聚焦时出现下划线。 |
| 日程、天气 | 原表单、待办／事件、通知联动、撤回和编辑；原城市／凭据弹窗和设置。天气迟到的首个读数更新自然宽度，隐藏通知页不提前标记新通知已读。 |

## 源码与匹配宿主证据

以下为本轮实际退出 0 的检查；发布物的独立结果另列，不能混用宿主摘要。

- [Core：7,767 项](../../../artifacts/core-final-ten.log)、[插件运行时：27 项](../../../artifacts/plugin-host-final-ten.log)、[独立包完整性和恢复](../../../artifacts/official-package-final-ten.log)。
- [宿主工具栏和交互：51 项](../../../artifacts/toolbar-integration-ten.log)，覆盖原握柄命中、无收起按钮、供给指针样本、键盘租约、原生转发及公共设置重建后保留页面状态。
- [25 设置路由与运行时错误记录](../../../artifacts/full-settings-render-ten/candidate-render-metadata.json)、[设置生命周期](../../../artifacts/settings-lifecycle-ten.log)、[主题](../../../artifacts/theme-parity-ten.log)。
- [通知详情](../../../artifacts/notice-focus-ten.log)、[日程联动](../../../artifacts/notice-addon-host-ten.log)、[注意力及验证码](../../../artifacts/attention-render-ten-verified.log)、[音乐丰富数据与收起提示](../../../artifacts/music-render-ten-final-verified.log)。
- 最后帮助链接修正后的 [Mail／Agent 24 项](../../../artifacts/mail-agent-links-final.log)、[中转／同步 117 项](../../../artifacts/shelf-sync-links-final.log)。
- [Windows 托管子集：306 项](../../../artifacts/windows-hosted-final-ten.log)、[Windows 桌面入口：408 项](../../../artifacts/windows-desktop-final-ten.log) 均退出 0。桌面入口包含本机读数和原生适配检查，仍不等于实体鼠标操作或桌面截图通过。

验证码和中转的旧检查曾仅访问 `TextBlock.Text`，漏读实际 `Run`；文件名称又分为文件名和扩展名两个控件。检查已改为读取真正渲染的富文本和可见文件行，保留原断言要求，未修改业务绘制绕过检查。音乐夹具也已移除对产品核心中不存在的私有 Model DLL 的强引用，未把业务程序集塞回核心。

## R11 历史发布物与重验

第十一轮最终目录为 [dev-restored-20261203-r11](../../../artifacts/dev-restored-20261203-r11)，含核心、便携版、安装器、传感器工具和 13 个独立插件 ZIP。[构建日志](../../../artifacts/dev-restored-publish-r11.log) 退出 0；[18 项摘要及更新清单复算](../../../artifacts/dev-restored-r11-hashes.json) 全部一致。

宿主 `BrimDeck.dll` SHA-256 为 `4BE4F1E287BEC0B611C6CA701811893D2404B125BB713157A42F524DB02B269E`。核心 ZIP 为 `34277B3BCF0B9363E5FEE713E202AD2DF0F08223645BFC4F5EB5B045A947AAC5`，便携 ZIP 为 `2A8D2DF1390A4DC356A57379905107617BF5224D3756B54E8949FAC94CD41716`。

最终宿主的 [14 场景结果](../../../artifacts/dev-restored-r11-acceptance.json) 全部通过。[会话恢复后的重跑](../../../artifacts/dev-restored-r11-unlocked-wpf/results.json) 证明完整页面与搜索动画场景均退出 0，真实窗口可激活、搜索编辑器获得系统键盘焦点；早先拒绝访问的结果保存在 [恢复前记录](../../../artifacts/dev-restored-r11-acceptance-before-unlock.json)，未抹去或改写原失败日志。[25 设置路由](../../../artifacts/dev-restored-r11-wpf-retry/full-settings-render/candidate-render-metadata.json) 的 `failedRoutes` 和 `runtimeErrors` 均为空。最终同步页 [实际 WPF 图](../../../artifacts/dev-restored-r11-wpf-retry/full-settings-render/settings-18-clipboard-sync.png) 已复核原帮助链接样式。

最终独立 ZIP [完整日志](../../../artifacts/dev-restored-r11-zips-verified.log) 退出 0：从空核心开始，分别验证新配置、旧备份导入、旧模块化配置升级、原配置字节级备份及旧程序回滚；Desk／Side 两套方案显隐独立。时钟停用、撤回、保留数据卸载、重装及重启均通过。全部 13 包逐个激活、打开原设置、停用、保留数据卸载重装、清除数据卸载重装后，8 个展开页实际装配成功；新进程再次从安装存储启动，13 包全部 Active、保存的页面布局恢复。该日志使用最终核心 ZIP 和最终独立插件 ZIP，不依赖开发输出目录的包。

发布物未安装到用户现有程序目录，未替换用户配置；实际安装器安装、账号授权与设备现场步骤不计入上述通过结果。所有重做前的失败日志都保留，正式交付仅引用本节已核对的日志与摘要。

复测使用 [Test-DevExperience.ps1](../../../scripts/Test-DevExperience.ps1)，为每项记录原退出码；只在唯一失败为搜索焦点、窗口激活明确失败且系统指针也不可读时标记 `blocked-desktop`，仍保留原退出码 1。其他错误保持 `failed`。脚本退出 2 表示桌面条件阻塞，退出 1 表示其他失败，退出 0 才是所有所选检查通过。自包含发布物始终使用随包提供的 runtimeconfig 和 deps 文件，并为测试入口提供同一宿主的 deps 别名供插件宿主读取平台程序集清单。前期运行器曾缺少这一别名，导致框架程序集解析失败；对应失败日志保留，不计入产品通过证据。

## 未完成的桌面与现场条件

当前只读探针 [performance-desktop-ten.json](../../../artifacts/performance-desktop-ten.json) 记录 `PointerReadable=false`；搜索控件已加载、可见、可编辑、属于正确窗口，但 `Activate()=False`。用户回复解锁后再次通过 Windows Computer Use 激活窗口，仍返回 `GetCursorPos failed: 拒绝访问 (0x80070005)`；未发送实体指针输入，也未用历史性能代替本轮性能。已核实代理和 Explorer 均位于活动的远程桌面会话 2（`rdp-tcp#16`），而用户解锁的是 BuildPC 本机控制台，两个桌面不同。已请求恢复代理所在远程会话的可交互访问，不修改 Windows 会话或安全设置绕过限制。

用户随后恢复了代理所在远程会话，系统指针已可读取，原两项焦点检查通过。Windows Computer Use 的窗口图像捕获仍连续返回 `FrameArrived timed out`／`window capture timed out`，可访问控件树读取可用；不宣称桌面合成器截图已通过。现正运行同一显示器和样本下的基线／候选各三轮首次及日常启动性能，日程首帧逐轮核对 234 ms 上限；实体悬停、移出、两种状态边缘调整与实际输入单列核验。

真实第三方账号／客户端、远端测试邮箱、两台配对设备、双显示器、传感器管理员权限及旧 `30900738` 独立 Windows 账户逐帧对照，仍按 [执行计划现场清单](../2026-12-02-restore-modular-desktop-experience-implementation.md) 单独记录。这些条件不代替软件缺陷修复，也不计入自动通过结果。
