# Third-party SDK execution evidence

Baseline: `b766ac0ab7e35ddad6cd5671ba46a7d266622043`, Windows x64
10.0.19045, SDK 10.0.404 from `%LOCALAPPDATA%/BrimDeckToolchains`.
The initial PATH selected SDK 8.0.403: build and both console suites returned
NETSDK1045/exit 1. Selecting the existing SDK 10 corrected the environment.

Task 1 build and both baseline suites subsequently returned exit 0. PluginHostTests
reported 27 checks. Machine-readable commands, exit codes and summaries are in
`.artifacts/third-party-baseline/baseline.json`; original logs are beside it.
The standalone UI driver builds without references to host projects. Its old-host
desktop probe remains pending a dedicated interactive profile. Source inspection
confirms the existing import requires a selected official ID; this is not recorded
as a completed black-box UI assertion.

Task 2 SDK tests first failed because the public SDK project/API did not exist.
The initial implemented SDK suite passed 13 checks. Task 3 store tests first
failed because ExternalPackageStore did not exist, then passed 21 checks,
including three interrupted-install recovery points. These are development
checks; they do not establish the final frozen-host or real-service acceptance.

Remaining task completion and release evidence will be appended after verification.

Tasks 2–6 development verification now passes **71** console checks (SDK 13,
store 21, runtime 12, update 25). Update checks restart real stores and worker
processes, persist settings through a file-backed store, execute both versions,
roll back initialization failures and verify staged credential writes. Four
transaction interruption points, recovery persistence failure, and partial
old-version deletion are covered. Credential transaction tests use encoded test
values; the desktop implementation uses Windows DPAPI CurrentUser encryption.

`third-party-page` passes six checks on the interactive Windows desktop, including
installation registration, two independent WPF pages, focus/selection retention,
hide/reopen and disabling. The generic driver is separately compiled and has no
host assembly references. This integration suite does not replace the final
separate-process installed-host acceptance.

The read-only code review identified five defects. Regressions first reproduced
them, then verified fixes: one-use prepared sessions, durable recovery before
journal cleanup, retryable post-commit garbage collection, dropping expired
responses, and atomic SDK-owned page snapshots/sequence numbers. Windows also
requires candidate directories to be placed before launching a child process;
version publication now switches only the index.

SDK draft publishing was tested in new output directories. It uncovered both a
stale same-version global NuGet cache and repeated CLI source-argument handling;
the independent template now restores with an explicit NuGet.Config and its own
packages directory, then publishes without restoring again. Draft 3 succeeds and
contains a self-contained packer, precompiled UI driver, documentation, local
NuGet package, offline DLL reference and an archived Counter binary. Formal
freeze and independent Hy-MT2 experiments remain pending at this checkpoint.

Broader regression passed: core **7,767**, media **91**, Windows hosted **294**,
original plugin runtime **27**, and the official package suite (all exit 0).
The final full solution build passed with only two existing CS0649 warnings in
WindowsHost.RelayWindow, compiled by the Windows fixture. The exact planned
`third-party-page` command including `-p:Platform=x64` passes all six checks.

The separate-process UI attempt used a new explicit profile. Startup and navigation
were observed, but the native file dialog could not be driven. Computer Use also
reported screenshot FrameArrived timeout and GetCursorPos access denied. A desktop
availability clarification is pending; the test is not marked passed. Its process
was terminated and the profile retained for evidence. Avoid rebuilding a binary
directory while its test host is running; that attempt correctly failed with
MSB3021/MSB3027 file locks and was rerun after stopping the owned test process.

Release selection deviates from the plan's stable-version lookup: the current
official manifests require host **1.4.0**, so publishing the latest stable 1.3.3
would disable existing plugins. The experiment uses the already present
**1.4.0-alpha.2** release notes/version instead; no release notes are modified.

Final pre-freeze checks: **75** platform assertions (SDK 13, store 24, runtime 13,
update 25), plus **seven** WPF page checks. The additional assertions cover orphan
staging cleanup, cancelling an update during candidate startup, toggling an owned
page, and two actual streamed append messages in the independent Counter sample.

The first full release packaging run completed as a dry run. PE metadata inspection
showed its host had already compiled before the last optional page-toggle contract
landed, while the later SDK attachment contained the new API. That output is not
the frozen baseline. The final release is rebuilt from a fixed, clean tracked
source commit before starting the independent author experiment.

The first frozen build used commit `0b1484ce`. Its SDK-only Hy-MT2 author
experiment passed 66 checks and produced independently archived v1, v2 and an
intentional handshake failure package. Real UI import succeeded after correcting
the driver to distinguish a shell item from the native Open button sharing ID 1.
The live settings screenshot showed a successful connection, but the host exposed
the status control ID as its accessibility name. The new WPF regression reproduced
this failure, then passed all nine checks after binding status accessibility names
to their visible text. This is a host change: the previous frozen distribution is
retained as a failed experiment, and final acceptance restarts from a new full
release and fresh profile. The driver now requires explicit import completion and
candidate failure evidence, tests actual clipboard content, and rejects unexpected
files outside the declared mutable package store. OCR teardown is not claimed
without observing a real selection window.

An additional real-window probe showed the external Open command used pointer
navigation, so a pointer outside the panel immediately dismissed it. The actual
registered-panel regression failed before the fix. External navigation now uses
the existing keyboard opening policy, as numeric page shortcuts already do;
the full page suite passes with the panel remaining open. The interrupted second
release is not a baseline. Final release generation restarts from the next clean
commit, followed by the SDK-only author and installed-user experiments.

Further separate-process development acceptance exposed desktop integration gaps
not covered by the portable store fixtures: restoring a null credential snapshot
when its directory never existed; recreating a page after settings changes;
discarding page instances during temporary fullscreen suppression; retaining the
global Escape reservation while suppressed; and reverting an explicit screen
context read after the panel takes keyboard focus. Each now has a failing-then-
passing WPF regression. The page suite passes **18** checks, and the independent
Hy-MT2 project still passes **66** checks. A separate OCR-tail experiment passes
actual public-text Windows OCR plus real-service translation, Escape, disabling a
delayed translation, and cold command-triggered OCR followed by uninstall. It
observes overlay disappearance and actual child-process exit. Temporary navigation
instrumentation was removed before the next release build.

The release driver now uses real keyboard gestures for WPF checkboxes because
UI Automation Toggle alone does not raise their Click handlers. OCR gestures are
scoped to the exact plugin directory and a separate public-text target, including
the appropriate monitor overlay. Reports include tool/package hashes and identify
physical display and missing-language fallback cases that this machine cannot
establish. Final frozen-host acceptance is recorded separately from these
development/retry experiments below.

The `7d3aea59` full release produced 21 artifacts and a clean 446-file baseline.
Its independent v1/v2 packages passed 65/66 author checks. The formal portable
flow executed v1, restart, v2's real clipboard feedback, both rollback paths,
real-service translation, Windows OCR and Escape without changing the host.
The last cold OCR command exposed an initial-focus notification dropped before
the page's first snapshot completed; a warm retry opened the overlay. A controlled
transport barrier now reproduces that defect with actual keyboard focus. After
snapshot completion the host reports the current visible page's actual focus.
All **20** page checks and the complete OCR tail then pass. This host correction
requires one final new freeze; the `7d3aea59` failure remains separate evidence.

The first PATH-filter experiment still found a dotnet alias in `D:/Apps/alias`;
it did not invoke the SDK but is not evidence that dotnet was unavailable. Final
user runs use a Windows-only PATH and explicitly assert no dotnet command exists.

Final acceptance is complete for frozen source
`9b3fdbd12a3a0b9a8cb169a5bdddb1972043b24d`, host **1.4.0-alpha.2**, SDK
**1.0.0**, protocol **1**. The full publisher completed and froze **21** release
artifacts. The author rebuilt all three self-contained packages from this exact
SDK, including its DLL hash; dependency inspection found only the public SDK among
BrimDeck assemblies. Independent v1/v2 tests pass **65/66** checks.

Both real-window user runs pass **24** checks each with dotnet unavailable on a
Windows-only PATH and copied binary/package/tool inputs. Portable mode uses the
installation's package store; ordinary mode uses the isolated data profile's
store. Ordinary mode tests the same frozen files without four portable-specific
markers/aliases, not changes to installer registration. Independent final hashes
confirm **446/442** immutable files respectively, with **zero differences**.
Both flows include the cold OCR command after re-enabling, OCR selection/Escape,
real-service translation, rollback in enabled and disabled states, and uninstall
with overlay disappearance and actual process exit.

Durable delivery and evidence:
`D:/Projects/BrimDeck/artifacts/third-party-sdk-20261203-final/README.md`.
The archived package digests are:

- v1 `1.0.0`: `63923349a90ce44415e9a19c8340e4bb3ffacfa7d382547d8421b25c39ce7c0f`
- v2 `1.1.0`: `fe0e2e7635b3d37f969672994c573eccd58d1eec497e4eefa7d2397d241840c1`
- failing `1.2.0`: `cbfd879aca527fd3862af4ae5e6ccbbebfafedc60248a7bf27476d6fed053d95`

The reports retain unverified missing-OCR-language fallback, physical
negative-coordinate/mixed-DPI displays, and narrow/high-DPI visual review. The
actual machine has English and Simplified Chinese OCR languages and a 1920x1080
virtual desktop; negative-coordinate geometry and blank-image OCR have separate
checks. The original old-host UI import attempt remains an environment failure,
not a fabricated successful baseline test. Original Python configuration and the
three user-provided untracked plan documents were not modified. No host source or
installed binary changed after this final freeze.

## 2026-12-03 用户反馈纠正

用户实装的 Hy-MT2 1.2.0 来自 `final4/broken`，与预握手退出的故障样本 DLL 摘要相同。新增正常 1.3.0 包，并以实际故障样本验证升级、握手、配置保留和独立设置页保存热键。故障样本发布器改为显式 `DO-NOT-INSTALL` 名称、清单警告和警告文件；纠正交付不含故障包。

删除宿主管理页对 Settings/Command/Hotkey 贡献的业务渲染：影响官方 13 包的 14 个重复设置链接、3 个业务按钮，以及外部包的重复快捷键编辑。独立插件设置路由和原有业务入口保留。宿主纠正便携版本为 1.4.0-alpha.3。

验证：管理页 46 项、真实 Hy 修复 10 项、SDK/存储/运行时/更新 75 项、独立 Hy 作者项目 66 项、官方默认宿主 12 项通过；宿主发布和驱动构建成功。完整桌面输入测试因 GetCursorPos 拒绝访问、前台焦点获取失败未完成，现有桌面运行实例未自动替换。验收脚本已从管理页命令迁至正常页面/热键导航；已存在页面时的聚焦步骤不计作热键触发验证。

纠正交付：`artifacts/third-party-sdk-20261203-correction/README.md`。完整契约审计：`docs/plugin-sdk/contracts-and-permissions.zh-CN.md`，附录覆盖 80 个进程内接口及 SDK/传递类型，明确无 OS 沙箱、全量可变设置/跨包 Provider 与按包公开 RPC 的区别。
