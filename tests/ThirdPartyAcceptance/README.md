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
