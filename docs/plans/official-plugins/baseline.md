# 宿主拆分前的回归基线

提交 `30900738`，Release，Windows 10 专业版 x64（10.0.19045），16 个逻辑处理器，.NET SDK 10.0.404，单屏 1920×1080。双屏交互和性能留待另一台机器实测。

| 命令（仓库根目录） | 退出码 | 报告 |
|---|---:|---|
| `dotnet build BrimDeck.sln -c Release` | 0 | 0 错误、4 警告。CS8602 出现在 AgentSessions、NoticeDingTalkTests；CS0649 为 WindowsHost.RelayWindow，WPF 临时工程也报告了一次。 |
| `dotnet run --project tests/BrimDeck.Tests -c Release --no-build` | 0 | 7,623 项通过 |
| `dotnet run --project tests/BrimDeck.MediaTests -c Release --no-build` | 0 | 89 项通过 |
| `dotnet run --project tests/BrimDeck.WindowsTests -c Release --no-build -- --hosted` | 0 | 306 项通过 |
| `dotnet run --project tests/BrimDeck.WindowsTests -c Release --no-build` | 0 | 408 项通过 |

## 配置与备份

基线版的 `SettingsStore.Save/Load` 和 `ConfigBackup.Write/Read` 分别生成并读回 [旧配置](fixtures/settings.json) 和 [旧备份](fixtures/profiles.brimbackup)。输入为专门创建的两个方案，显示器标识为 fixture-a 和 fixture-b。样本不含私钥、历史或登录信息。备份版本为 1.4.0-alpha.2，写入配置的版本为 1.4.0。

| 核对值 | Desk | Side |
|---|---|---|
| 第一页 / 默认策略 | Weather / Hover | Music / Last |
| 天气页可见性与尺寸 | 开，832×306 | 关，608×222 |
| 收起栏前两项 | Clock、Weather | Weather、Clock |
| 刘海位置 / 秒 | 上 / 开 | 左 / 关 |
| 全局共享 | 两边均有 Tokyo 和 Paris，选中 Paris，来源 hefeng；Page1Hotkey 为 Ctrl+Alt+1 | 同左 |

## 单屏性能

使用基线桌面程序集，在新的 x64 WPF 进程内调用 `App.InitializeComponent`、`App.Run` 和 `App.ExitApplication`。三轮均从同一份无历史配置启动。禁用动画、用量来源和自动同步、剪贴板记录、通知岛/通知页、收起天气和天气警报。设置为收起显示监控，第一页为日程。GC 使用桌面工程的 ConserveMemory=5、Gen0MaxBudget=4194304 并关闭并发 GC。

启动时间从进程创建计到首个 ApplicationIdle 回调，此时要求一个面板已经可见。每轮等待 15 秒后采样 10 次，间隔一秒。CPU 为进程 CPU 增量除以墙钟时间和逻辑处理器数，工作集取十个读数的范围。用 `App.OpenPageFromHotkey(0)` 打开日程，计至下一次 WPF Rendering 回调，检查面板已展开且当前页为 Agenda。此项测到 WPF 帧回调，未测物理屏幕的像素呈现时间。机器文件缓存跨轮保留。

| 新进程 | 启动 (ms) | 收起 CPU | 工作集 (MiB) | 日程首次展开 (ms) |
|---|---:|---:|---:|---:|
| 1 | 3310.2 | 0.540% | 162.91–166.84 | 157.4 |
| 2 | 2780.7 | 0.743% | 164.02–166.01 | 234.0 |
| 3 | 3149.3 | 0.655% | 164.56–166.73 | 150.7 |

三轮在收起采样结束时均观察到 1 个系统采样器、1 个媒体会话适配器、1 个通知管道监听器。设备电量适配器、活动天气采集键和中转剪贴板监听器均为 0。这里计数取自实际服务实例，覆盖以上六个观察点。
