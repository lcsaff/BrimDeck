[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HostPath,
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$PluginV1,
    [Parameter(Mandatory)][string]$PluginV2,
    [Parameter(Mandatory)][string]$BrokenUpdate,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [string]$Driver = (Join-Path $PSScriptRoot 'driver/BrimDeck.AcceptanceDriver.exe'),
    [string]$RealServiceEndpoint,
    [switch]$KeepFailedHost
)
$ErrorActionPreference = 'Stop'
$hostFile = (Resolve-Path -LiteralPath $HostPath).Path
$install = Split-Path $hostFile -Parent
$evidence = [IO.Path]::GetFullPath($EvidenceDirectory)
if ($evidence.StartsWith($install + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Evidence must be outside the installed host.' }
if ((Test-Path $evidence) -and @(Get-ChildItem -LiteralPath $evidence -Force).Count) { throw 'Use a fresh evidence/profile directory.' }
[void][IO.Directory]::CreateDirectory($evidence)
$driverFile = (Resolve-Path -LiteralPath $Driver).Path
$baselineFile = if (Test-Path (Join-Path $Baseline 'baseline.json')) { Join-Path $Baseline 'baseline.json' } else { $Baseline }
$frozen = Get-Content -LiteralPath $baselineFile -Raw | ConvertFrom-Json
$report = [ordered]@{ outcome = 'failed'; sourceCommit = $frozen.sourceCommit; sdk = $frozen.sdk; packages = @(); checks = @(); unverified = @('Windows OCR missing-language fallback (OCR languages are installed)', 'negative-coordinate and mixed-DPI display selection', 'narrow desktop and high DPI visual review') }
$report.driverSha256 = (Get-FileHash -LiteralPath $driverFile).Hash.ToLowerInvariant()
$report.scriptSha256 = (Get-FileHash -LiteralPath $PSCommandPath).Hash.ToLowerInvariant()
foreach ($package in @($PluginV1, $PluginV2, $BrokenUpdate)) {
    $file = Get-Item -LiteralPath $package
    $report.packages += @{ file = $file.Name; sha256 = (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant() }
}
$profile = Join-Path $evidence 'profile'
$script:hostProcess = $null
$server = $null
$ocrTarget = $null
$packageRoot = Join-Path $(if (Test-Path (Join-Path $install 'BrimDeck.portable')) { $install } else { $profile }) 'plugin-store/external/versions/hymt2.translator'
$report.packageStore = [IO.Path]::GetFullPath($packageRoot)
function Start-TestHost {
    $start = [Diagnostics.ProcessStartInfo]::new($hostFile)
    $start.UseShellExecute = $false
    $start.ArgumentList.Add('--data-directory'); $start.ArgumentList.Add($profile); $start.ArgumentList.Add('--settings')
    $script:hostProcess = [Diagnostics.Process]::Start($start)
}
function Steps([string]$label, [object[]]$actions) {
    $path = Join-Path $evidence "$label.steps.json"
    ConvertTo-Json -InputObject @($actions) -Depth 8 | Set-Content -LiteralPath $path -Encoding utf8
    & $driverFile steps $script:hostProcess.Id $path (Join-Path $evidence $label) *> (Join-Path $evidence "$label.log")
    if ($LASTEXITCODE -ne 0) { throw "Desktop assertions failed: $label. See $evidence" }
    $report.checks += $label
}
function Import-Package([string]$label, [string]$path, [string]$version, [string]$candidateVersion = $version, [switch]$ExpectFailure) {
    $actions = @(
        @{ action='click'; id='settings.plugins'; timeoutMs=90000 }, @{ action='click'; id='settings.plugins.import' },
        @{ action='file'; value=(Resolve-Path -LiteralPath $path).Path },
        @{ action='wait-text'; contains="hymt2.translator`n$candidateVersion`n" }, @{ action='click'; id='dialog.confirm' },
        @{ action='wait-absent'; id='dialog.confirm' }
    )
    $actions += if ($ExpectFailure) { @{ action='wait'; id='settings.plugins.importStatus'; contains='Plugin exited before connecting.'; timeoutMs=60000 } }
        else { @{ action='wait'; id='settings.plugins.importStatus'; value='安装完成'; timeoutMs=60000 } }
    $actions += @(
        @{ action='wait-enabled'; id='settings.plugins.import' },
        @{ action='wait-enabled'; id='hymt2.translator'; timeoutMs=60000 },
        @{ action='wait'; id='hymt2.translator.package'; contains=$version; timeoutMs=30000 }, @{ action='screenshot' }
    )
    Steps $label $actions
}
function Translate([string]$label) {
    $actions = @(
        @{ action='click'; id='settings.plugins' }, @{ action='open-hotkey-page'; id='input'; value='T' },
        @{ action='wait'; id='serviceStatus'; contains='已' }
    )
    if ($label -eq 'v1-stream') { $actions += @{ action='select'; id='target'; value='日语' } }
    $actions += @(
        @{ action='wait'; id='target'; value='日语' },
        @{ action='set'; id='input'; value='公开验收示例' }, @{ action='click'; id='translate' },
        @{ action='wait'; id='output'; value='Hello '; timeoutMs=15000 },
        @{ action='wait'; id='output'; value='Hello world.' }, @{ action='wait'; id='status'; contains='完成' }, @{ action='screenshot' }
    )
    Steps $label $actions
}
function Compare-FrozenHost {
    $portable = Test-Path -LiteralPath (Join-Path $install 'BrimDeck.portable')
    $differences = @()
    foreach ($file in $frozen.installedFiles) {
        if (!$portable -and $file.path -in @('BrimDeck.portable', 'BrimDeck.full-only', 'brim.exe', 'BrimDeck.Notify.exe')) { continue }
        $path = Join-Path $install $file.path
        if (!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -ne $file.length -or (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -ne $file.sha256) { $differences += $file.path }
    }
    $expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $frozen.installedFiles) { [void]$expected.Add($file.path.Replace('\','/')) }
    foreach ($file in Get-ChildItem -LiteralPath $install -File -Recurse) {
        $relative = [IO.Path]::GetRelativePath($install, $file.FullName).Replace('\','/')
        if (!$relative.StartsWith('plugin-store/', [StringComparison]::OrdinalIgnoreCase) -and !$expected.Contains($relative)) { $differences += "extra:$relative" }
    }
    $report.fileDifferences = $differences
    $report.distribution = if ($portable) { 'portable' } else { 'installed' }
    if ($differences.Count) { throw "Frozen host changed: $($differences -join ', ')" }
    $report.checks += 'zero immutable host and official-resource differences'
}
try {
    Compare-FrozenHost
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0); $listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
    $serviceStart = [Diagnostics.ProcessStartInfo]::new($driverFile); $serviceStart.UseShellExecute=$false; $serviceStart.CreateNoWindow=$true
    $serviceStart.ArgumentList.Add('service'); $serviceStart.ArgumentList.Add("$port"); $server=[Diagnostics.Process]::Start($serviceStart)
    Start-TestHost
    Import-Package 'install-v1' $PluginV1 '1.0.0'
    Steps 'configure' @(
        @{ action='click'; id='hymt2.translator.settings' }, @{ action='wait'; id='endpoint'; contains='http' }, @{ action='set'; id='endpoint'; value="http://127.0.0.1:$port" },
        @{ action='click'; id='connect' }, @{ action='wait'; id='connection'; contains='已连接' }
    )
    Translate 'v1-stream'
    Steps 'stop-and-resubmit' @(
        @{ action='set'; id='input'; value='公开停止验收示例' }, @{ action='click'; id='translate' },
        @{ action='wait'; id='output'; value='Hello ' }, @{ action='click'; id='stop' },
        @{ action='wait'; id='status'; value='已停止' }, @{ action='wait'; id='output'; value='Hello ' },
        @{ action='click'; id='copy' }, @{ action='wait-clipboard'; value='Hello ' },
        @{ action='click'; id='translate' }, @{ action='wait'; id='output'; value='Hello world.' },
        @{ action='wait'; id='status'; value='完成' }, @{ action='screenshot' }
    )
    Steps 'exit-v1' @(@{ action='click'; id='settings.general' }, @{ action='click'; id='settings.exit' })
    if (!$script:hostProcess.WaitForExit(10000)) { throw 'Host did not exit after the UI exit action.' }
    Start-TestHost
    Translate 'v1-after-restart'
    Import-Package 'update-v2' $PluginV2 '1.1.0'
    Translate 'v2-stream'
    Steps 'v2-copy-feedback' @(@{ action='click'; id='copy' }, @{ action='wait'; id='status'; contains='已复制' }, @{ action='wait-clipboard'; value='Hello world.' }, @{ action='screenshot' })
    Import-Package 'broken-update-rollback' $BrokenUpdate '1.1.0' '1.2.0' -ExpectFailure
    Translate 'v2-after-broken-update'
    Steps 'disable-reenable' @(@{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator' }, @{ action='wait'; id='hymt2.translator.package'; contains='已停用' }, @{ action='wait-toggle'; id='hymt2.translator'; value='off' }, @{ action='click'; id='hymt2.translator' }, @{ action='wait-toggle'; id='hymt2.translator'; value='on' })
    Translate 'v2-after-reenable'
    Steps 'disable-before-update' @(@{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator' }, @{ action='wait-toggle'; id='hymt2.translator'; value='off' }, @{ action='wait'; id='hymt2.translator.package'; contains='已停用' })
    Import-Package 'disabled-broken-update' $BrokenUpdate '1.2.0'
    Steps 'first-activation-rollback' @(@{ action='wait-toggle'; id='hymt2.translator'; value='off' }, @{ action='click'; id='hymt2.translator' }, @{ action='wait'; id='hymt2.translator.package'; contains='Plugin exited before connecting.'; timeoutMs=30000 }, @{ action='wait'; id='hymt2.translator.package'; contains='1.1.0'; timeoutMs=30000 })
    Translate 'v2-after-disabled-update-rollback'
    if ($RealServiceEndpoint) {
        Steps 'real-service' @(
            @{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator.settings' },
            @{ action='set'; id='endpoint'; value=$RealServiceEndpoint }, @{ action='click'; id='connect' },
            @{ action='wait'; id='connection'; contains='已连接' }, @{ action='click'; id='settings.plugins' },
            @{ action='open-hotkey-page'; id='input'; value='T' }, @{ action='set'; id='input'; value='Hello world.' },
            @{ action='click'; id='translate' }, @{ action='wait-nonempty'; id='output'; value='Hello world.'; timeoutMs=60000 }, @{ action='wait'; id='status'; contains='完成'; timeoutMs=60000 }, @{ action='screenshot' }
        )
    } else { $report.unverified += 'real Hy-MT2 service endpoint was not supplied' }
    $targetStart = [Diagnostics.ProcessStartInfo]::new($driverFile); $targetStart.UseShellExecute=$false; $targetStart.CreateNoWindow=$true
    $targetStart.ArgumentList.Add('ocr-target'); $ocrTarget=[Diagnostics.Process]::Start($targetStart)
    Steps 'windows-ocr' @(
        @{ action='click'; id='ocr' }, @{ action='wait-ocr'; value=$packageRoot },
        @{ action='ocr-select'; name="$($ocrTarget.Id)"; value=$packageRoot },
        @{ action='wait'; id='input'; contains='HELLO OCR'; timeoutMs=15000 },
        @{ action='wait'; id='status'; value='完成'; timeoutMs=60000 }, @{ action='screenshot' }
    )
    Steps 'ocr-escape' @(
        @{ action='click'; id='ocr' }, @{ action='wait-absent'; id='input' }, @{ action='ocr-escape'; value=$packageRoot },
        @{ action='wait-ocr-absent'; value=$packageRoot }, @{ action='click'; id='settings.plugins' },
        @{ action='open-hotkey-page'; id='input'; value='T' }, @{ action='wait'; id='status'; value='已取消截图' }
    )
    if (!$ocrTarget.HasExited) { $ocrTarget.Kill(); $ocrTarget.WaitForExit() }
    Steps 'delayed-service' @(
        @{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator.settings' },
        @{ action='set'; id='endpoint'; value="http://127.0.0.1:$port/delay" }, @{ action='click'; id='connect' },
        @{ action='wait'; id='connection'; contains='已连接' },
        @{ action='click'; id='settings.plugins' }, @{ action='open-hotkey-page'; id='input'; value='T' },
        @{ action='wait'; id='serviceStatus'; contains='已' },
        @{ action='set'; id='input'; value='公开取消示例' }, @{ action='click'; id='translate' },
        @{ action='wait'; id='status'; contains='翻译中' }, @{ action='click'; id='settings.plugins' },
        @{ action='click'; id='hymt2.translator' }, @{ action='wait'; id='hymt2.translator.package'; contains='已停用' },
        @{ action='click'; id='hymt2.translator' }
    )
    Steps 'uninstall-during-ocr' @(
        @{ action='open-hotkey-page'; id='input'; value='T' }, @{ action='click'; id='ocr' }, @{ action='wait-ocr'; value=$packageRoot },
        @{ action='click'; id='hymt2.translator.remove' },
        @{ action='wait-absent'; id='hymt2.translator.package' }, @{ action='wait-ocr-absent'; value=$packageRoot },
        @{ action='wait-plugin-exit'; value=$packageRoot }, @{ action='screenshot' }
    )
    Compare-FrozenHost
    $report.outcome = 'automated-passed-with-unverified-desktop-items'
} finally {
    $report.hostPid = $script:hostProcess.Id
    $report.servicePid = $server.Id
    $report.ocrTargetPid = $ocrTarget.Id
    if (!($KeepFailedHost -and $report.outcome -eq 'failed')) {
        if ($script:hostProcess -and !$script:hostProcess.HasExited) { $script:hostProcess.Kill($true); $script:hostProcess.WaitForExit() }
        if ($server -and !$server.HasExited) { $server.Kill($true); $server.WaitForExit() }
        if ($ocrTarget -and !$ocrTarget.HasExited) { $ocrTarget.Kill(); $ocrTarget.WaitForExit() }
    }
    $report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $evidence 'report.json') -Encoding utf8
}
if ($report.outcome -eq 'failed') { throw 'Installed-host acceptance failed.' }
Write-Output "Acceptance evidence: $evidence"
