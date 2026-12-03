# Third-party release acceptance

The build machine runs `Test-Baseline.ps1` and publishes the host, SDK and this
driver as separate artifacts. The author machine receives only the SDK and plugin
sources. The user machine receives the host, plugin archives and the published
UI driver; it must not build the host or load host assemblies into the driver.

Run desktop acceptance under a dedicated Windows user or a new portable profile.
Never use an existing personal profile. Keep evidence outside the installation.
The driver uses Windows UI Automation against the running process. It has no
reference to BrimDeck projects. A missing control is a product gap, a process or
desktop failure is an environment failure, and a nonzero baseline suite is a
baseline regression. These outcomes must remain distinct in reports.

`BrimDeck.AcceptanceDriver probe <pid>` searches the real plugin management page
for `settings.plugins.import`. On the pre-SDK baseline this returns exit 2
(`missing-install-path`); it must not be reported as a passing installation test.
Open plugin management in the dedicated test instance before probing it.

`Test-InstalledHost.ps1` accepts the frozen host, baseline JSON and independent
v1/v2/failing packages. Pass `-Driver` for the precompiled driver and optionally
`-RealServiceEndpoint http://127.0.0.1:8088` for a local real translation service.
It checks streamed updates, stop/resubmit, restart persistence, both rollback
paths, the clipboard, Windows OCR selection/Escape, and teardown during OCR.
OCR uses a separate driver window containing only `HELLO OCR`; it does not select
private desktop text. The driver requires an unlocked interactive desktop and
installed Windows OCR languages. Reports keep unavailable physical display cases
separate from passing assertions. `-KeepFailedHost` retains only this run's host,
service and OCR target for diagnosis; their PIDs are recorded in `report.json`.

The driver uses UI Automation for controls and real keyboard gestures for WPF
checkboxes: the Toggle provider alone changes IsChecked without raising Click.
OCR gestures verify ownership by the exact external package directory and choose
the matching overlay on the target display. Evidence and test profiles stay
outside the installation. Immutable file comparison rejects changes, missing
files and additions outside the declared writable `plugin-store` directory.
