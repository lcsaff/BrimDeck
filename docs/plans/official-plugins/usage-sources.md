# 独立宿主的 AI 用量来源

`brimdeck.usage` 创建采集器、定时器、缓存、价格目录和来源设置。面板的刷新按钮、刷新快捷键和定时刷新共用一个采集轮次。停用时先取消当前轮次、浏览器登录和外部进程，再等待延迟返回的读取结束。宿主提供面板配置和本机加密密钥存储，来源实例 ID 与原配置保持一致。

模型价格设为独立的插件设置项，旧入口 `legacy:4` 打开该设置。可搜索模型、更新目录、添加模型或覆盖现有价格。手动价格按美元／百万 Token 编辑，沿用 `manual-model-prices.json`，包括缓存读取和两种缓存写入价格。离线测试 `tests/BrimDeck.UsageTests` 验证旧文件加载、数值校验和保存后重新打开。

| 来源 | 独立宿主接入方式和用户可见差异 |
| --- | --- |
| Claude Code、Codex、Pi、Command Code | 保留本机会话统计；Claude Code 与 Codex 可选 WSL。Command Code 和 Codex 沿用已登录 CLI 的账户读取。Claude Code 沿用账户与本机历史；Claude 桌面客户端独立登录缓存由用量包在用户授权范围内读取，按当前账号选择未过期的 profile 凭据。 |
| Antigravity、Antigravity IDE | 使用本机用量统计记录。需要在线额度时，在来源设置启用已安装且已登录的 Antigravity CLI，通过其 `/usage` 报告读取；未安装、待登录或超时会区分显示。同时恢复运行中桌面应用和 IDE 的本机服务发现，优先读取服务文件并核对进程和监听端口，必要时查询命令行。 |
| Cursor | 恢复原生账户额度及跨设备 Token 统计接口，使用 Cursor 自己的本机登录记录。加密缓存按当前 Windows 用户解密，缺账号或解密失败时保留错误状态。 |
| Grok Bot | 关闭来源的在线读取即可使用已保存的本机额度记录。恢复桌面账户的在线读取路径，使用客户端当前活动账号的已保存凭据。 |
| ZCode、DeepSeek Harness、Kimi Code | 保留现有本机统计和账户读取路径，额度取决于相应应用中的登录和服务响应。 |
| OpenCode、Hermes | 保留本机 SQLite 用量统计。OpenCode 的 CLI 账户读取继续使用已有 CLI 登录，桌面数据库登录读取依照对应来源原有路径处理。Hermes 为统计来源。 |
| CodeAgent | 保留 CLI 会话统计。恢复账户额度与 CLI 自动续期，停用时取消并结束续期进程。 |
| Qoder、Qoder CN | 保留本机会话及 IDE 统计，通过已登录的 CLI 或 IDE 报告读取额度；桌面版登录文件也已恢复读取。 |
| QwenWork、QwenWork CN | 保留本机使用统计。恢复桌面版登录文件解密与账户额度请求。 |
| TRAE、TRAE CN | 保留现有个人账户额度读取。恢复加密本机数据库的只读内存解密查询，查询完成清零明文缓冲区。 |
| 小米 MiMo、MiMo 联合账户 | 从用量设置发起小米账号登录，登录会话加密保留在本机。MiMo Code 的本机统计独立读取。使用 API Key 的 MiMo、MiMo Token Plan 通过各自的来源配置。 |
| 豆包、豆包工作、Dola | 由使用者从用量设置发起浏览器登录。豆包及豆包工作共用豆包账号，Dola 使用自己的账号。刷新读已保存的对应会话。 |
| WorkBuddy、WorkBuddy AI、千问、QwenCloud | 在用量设置发起相应官网的账户授权。WorkBuddy 系列还可使用本机会话统计。 |
| 火山方舟、BytePlus ModelArk | 在用量设置选择浏览器授权，或提供 AccessKey ID 与 Secret Access Key。已配置的 AK/SK 优先。 |
| GLM、DeepSeek API、Kimi API、Kimi 开放平台、OpenCode Go、Command Code API、OpenRouter、New API、Sub2API、自定义 | 使用用量设置配置相应 API Key、站点或脚本。插件使用现有加密密钥存储，设置文件保留用于匹配的来源实例 ID。 |

在离线测试中，来源使用人工构造的本机记录、HTTP 响应和 CLI 输出。运行 `tests/BrimDeck.Tests` 覆盖各来源的读取与解析、缓存迁移、WSL 统计和在途取消。`tests/BrimDeck.IslandChecks` 的 `official-host usage` 模式验证安装目录中的程序集、设置写入和停用后再启用。真实第三方账号授权、服务额度和各应用的现场数据需使用最终候选逐项验收。

续做验证使用隔离生成的 Windows DPAPI 与 Chromium AES-GCM 样本验证 Cursor、Claude、Qoder 和 CodeAgent 读取，账号缺席返回未连接。原生适配器编译进用量包，宿主没有新增业务程序集引用。实际账户在线结果需用户登录对应客户端后现场验证。

浏览器登录支持取消，共享账户的设置行同步刷新状态。Antigravity 的 WMI 发现复用单个在途任务，超时只中止当前等待；真实原生工作登记在插件激活期，结束前保持正在停止状态，避免任务脱离卸载生命周期。
