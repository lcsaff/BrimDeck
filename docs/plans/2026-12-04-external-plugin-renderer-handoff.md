# 外部插件渲染器交付记录（2026-12-04）

**实现与可执行产物已交付；整个计划尚未完整验收。** 原生与自定义通道已实现，Windows 10 x64、真实 96 DPI 的桌面检查通过。用户确认当前远程会话提示“无法从远程会话更改显示设置”，因此真实 144／192 DPI（150%／200%）仍未验收；不能把阶段 A、阶段 B 或完整计划勾为全部完成。

执行要求见 [原计划](2026-12-03-external-plugin-renderer-implementation.md)。历史 H1—H3 checkpoint 保持历史状态，不代表本次最终证据。

## 交付位置与身份

- 最终分发目录：`D:/Projects/BrimDeck/artifacts/renderer-completion-20261204-003907/delivery-final/`。以该目录的 `renderer-ui-contract.json`、`SHA256SUMS.txt`、`README.zh-CN.md` 为准。其他 `release*`、`sealed-host`、`final-host`、`delivery` 目录是保留的中间构建，不是最终交付。
- 封存宿主：同一证据根下的 `accepted-host/`，版本 `1.4.0-alpha.4`。`BrimDeck.dll` SHA-256：`fa3f79f7f32d909efb42b2c03fc7bba41ab91bb86cb53615875ee1dd551a796b`。
- 源基线：`8ed2a40cbf84189a92e29d05e8f76ee9fcdd6c06` 加当前未提交工作区；不是该提交本身已有的新功能。`source-review.zip` 保存当前差异、相关文件及摘要，包含原有未提交工作，不把原有改动归为本任务新作。
- SDK 1.1.0 为冻结原生 H1 附件；SDK 1.2.0 包含 H1、Web 桥接及独立模板；wire protocol 保持 1。真正由 SDK 1.0.0 编译的兼容包另行保留。
- 自包含 Windows x64 宿主无需 .NET SDK；作者构建需要 .NET SDK 10。实际桌面为 Windows 10 专业版 build 19045，项目最低系统 build 19041。Web SDK 锁定 `Microsoft.Web.WebView2 1.0.4370.26`，已测 Runtime 与支持下限均为 `158.0.4370.45`。

## 检查点结果

| 检查点 | 已完成证据 | 完整状态 |
| --- | --- | --- |
| H1 | 清单、特性、组合／上限检查；135 项总回归；真正旧 SDK 二进制 4 项检查 | 已实现并验证 |
| H2 | tone／visible 增量与快照、缺段恢复、实例／代次隔离；独立设置导航与所有权校验 | 已实现并验证 |
| H3 | 通用工具栏、角标、双栏编辑器、设置表单、主题与编辑状态保留；456 条离屏 PASS 记录及真实桌面 | 已实现并验证；离屏 DPI 不是系统 DPI |
| H4 | 两插件 ID、20 张真实原生截图、700／530／360／840 DIP、流式更新、焦点／选区／独立滚动、旧页面检查 | 96 DPI 通过；144／192 DPI 未验收 |
| H5 | Installer、Portable／Core、SDK 1.1／1.2、打包器、文档、独立作者示例、契约与校验清单 | 产物交付；整体验收状态保留为未完成 |
| H6 | 真实透明 RegisteredPanelWindow、圆角裁剪、WPF 覆盖、Canvas／SVG、隐藏暂停与恢复、CPU／内存基线 | 96 DPI 承载验证通过；高 DPI 门槛未完成，采用结论仅为候选 |
| H7 | 资源清单／摘要与来源边界、nonce、消息／状态、Runtime 故障与恢复、关闭／停用清理；输入归属 | 已实现，回归与 96 DPI 桌面验证通过 |
| H8 | 仅 SDK 附件独立构建；两 ID／多实例、原生／Web 设置组合；真键盘／中文 IME／Tab／复制／滚轮／指针拖拽；AX 树、响应式、动画与减少动态效果；v1→v2 全宿主 DLL 摘要不变 | 96 DPI 通过；高 DPI 未验收，阶段 B 不能宣称完整完成 |

冻结 revision 6 的 HTML 内容和六张 PNG 已读取，并与真实原生截图逐项比较：一体工具栏、左右等宽文本区、5 DIP 角标、清单按钮顺序、错误只出现在只读输出、表单说明与密码显隐均有对应证据。通用夹具采用英文标签和模拟数据，没有 Hy-MT2 业务特判。实际字体、宿主导航和主题采用宿主原生呈现，不把设计图当成像素完全相同的实拍。

交互 `preview.html` 的 `file://` 浏览器打开受到工具安全限制而被拒绝；未绕过、未伪称交互预览成功运行。这是保留的执行流程偏差，HTML／PNG 阅读与真实 WPF 对照不能被写成浏览器预览已运行。

## 最终验证记录

以下路径相对于证据根 `artifacts/renderer-completion-20261204-003907/`；正式命令、退出码与摘要另见交付契约。

| 范围 | 证据 | 结果 |
| --- | --- | --- |
| 宿主发布 | `accepted-host-publish.log` | 退出 0 |
| 检查程序构建 | `final-checks-build.log` | 退出 0，0 警告、0 错误 |
| 协议／SDK／运行时全回归 | `regression-release.log` | 退出 0，135 checks |
| 真正 SDK 1.0.0 兼容 | `legacy-release-accepted.log` | 退出 0，4 checks |
| 离屏模型 | `model-release.log` | 退出 0，456 条 PASS；不代替真实 DPI |
| 原生桌面 | `native-100.log`、`native-100/` | 退出 0，实际 DPI 96 |
| 旧外部页面 | `third-party-page-release.log` | 退出 0 |
| 合成／性能 | `composition-final.log`、`composition-final/` | 退出 0；首开 968 ms；完整原始分阶段数据保留 |
| 独立复杂插件最终桌面 | `acceptance-final.log`、`acceptance-final/` | 退出 0，实际 DPI 96；所有输入项与暂存文字重载通过 |
| 独立 SDK／作者 | `sdk-reviewed.log`、`studio-reviewed-author.log` | 退出 0；作者只复制 SDK 附件模板，引用公开 SDK |
| 真实 EXE 启动／退出 | `executable-smoke/result.json` | 自身目录 coreclr；默认原生页 WebView 子进程 0；驱动与宿主退出 0 |
| 代码／基线审查 | `final-code-review.md`、`baseline-preservation-final-review.json` | 原有 7 个已跟踪脏文件改动保留；无合并冲突；无剩余已知 Critical／Important 源码问题 |

`acceptance-final/sealed-host-update-proof.json` 记录实际执行的宿主与封存宿主的全部产品 DLL 摘要，v1／v2 期间保持一致。`studio-reviewed/author-build.json` 记录业务 DLL 在两个包中不变；v2 只修改包版本、HTML 和 CSS。旧失败、红绿测试及中间构建均保留，不能拿它们代替或混入上述最终成功结果。

性能数据是本机远程桌面的一秒分段实测，不是普遍性能保证。该次 Web 浏览器在空闲／隐藏采样的 CPU 增量为 0，释放后记录的浏览器内存为 0；宿主自身基线与各阶段的原始 CPU／内存值均在 JSON 中，没有隐去宿主开销。

## 明确边界与剩余验收

原生 HTML Drag and Drop／外部文件拖放不声明支持；当前 WPF CompositionControl 缺少对应 OLE drop-target 转发。独立模板使用页面自己的 Pointer Events 完成真实内部拖拽；宿主没有插件专用拖拽分支。任意原生 WPF 程序集嵌入也不声明支持。

远程会话关闭系统动画时，模板默认静态绘制业务图表并遵守 reducedMotion；明确点击页面自己的 Preview motion 可预览 Canvas 动画，再点击 Stop 恢复停止。验证没有伪造系统偏好或宿主 context。

在能够修改系统缩放的本机交互桌面，分别于 150% 和 200% 运行 `external-plugin-presentation` 与封存宿主上的 `custom-plugin-view`，确认报告的真实窗口 DPI 为 144／192，并复查截图与输入，随后恢复原系统缩放。完成这些条件并解决／明确接受交互预览的流程偏差之前，`fullPlanComplete` 必须保持 false。

没有修改 `D:/Projects/hy-mt2-widget` 的产品文件；没有合并、提交、推送或发布到外部服务。交付仅位于宿主工作区。
