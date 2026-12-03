[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HostPath,
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$PluginV1,
    [Parameter(Mandatory)][string]$PluginV2,
    [Parameter(Mandatory)][string]$BrokenUpdate,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [string]$Driver = (Join-Path $PSScriptRoot 'driver/BrimDeck.AcceptanceDriver.exe'),
    [string]$RealServiceEndpoint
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
$report = [ordered]@{ outcome = 'failed'; sourceCommit = $frozen.sourceCommit; sdk = $frozen.sdk; packages = @(); checks = @(); unverified = @('real Windows OCR selection and missing-language behavior', 'negative-coordinate and mixed-DPI display selection', 'narrow desktop and high DPI visual review') }
foreach ($package in @($PluginV1, $PluginV2, $BrokenUpdate)) {
    $file = Get-Item -LiteralPath $package
    $report.packages += @{ file = $file.Name; sha256 = (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant() }
}
$profile = Join-Path $evidence 'profile'
$script:hostProcess = $null
$server = $null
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
function Import-Package([string]$label, [string]$path, [string]$version) {
    Steps $label @(
        @{ action='click'; id='settings.plugins' }, @{ action='click'; id='settings.plugins.import' },
        @{ action='file'; value=(Resolve-Path -LiteralPath $path).Path }, @{ action='click'; id='dialog.confirm' },
        @{ action='wait'; id='hymt2.translator.package'; contains=$version; timeoutMs=30000 }, @{ action='screenshot' }
    )
}
function Translate([string]$label) {
    Steps $label @(
        @{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator.open' },
        @{ action='set'; id='input'; value='公开验收示例' }, @{ action='click'; id='translate' },
        @{ action='wait'; id='output'; contains='Hello '; timeoutMs=15000 },
        @{ action='wait'; id='output'; contains='Hello world.' }, @{ action='screenshot' }
    )
}
function Compare-FrozenHost {
    $portable = Test-Path -LiteralPath (Join-Path $install 'BrimDeck.portable')
    $differences = @()
    foreach ($file in $frozen.installedFiles) {
        if (!$portable -and $file.path -in @('BrimDeck.portable', 'BrimDeck.full-only', 'brim.exe', 'BrimDeck.Notify.exe')) { continue }
        $path = Join-Path $install $file.path
        if (!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -ne $file.length -or (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -ne $file.sha256) { $differences += $file.path }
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
        @{ action='click'; id='hymt2.translator.settings' }, @{ action='set'; id='endpoint'; value="http://127.0.0.1:$port" },
        @{ action='click'; id='connect' }, @{ action='wait'; id='connection'; contains='已连接' }
    )
    Translate 'v1-stream'
    Steps 'exit-v1' @(@{ action='click'; id='settings.general' }, @{ action='click'; id='settings.exit' })
    if (!$script:hostProcess.WaitForExit(10000)) { throw 'Host did not exit after the UI exit action.' }
    Start-TestHost
    Translate 'v1-after-restart'
    Import-Package 'update-v2' $PluginV2 '1.1.0'
    Translate 'v2-stream'
    Steps 'v2-copy-feedback' @(@{ action='click'; id='copy' }, @{ action='wait'; id='status'; contains='已复制' }, @{ action='screenshot' })
    Import-Package 'broken-update-rollback' $BrokenUpdate '1.1.0'
    Translate 'v2-after-broken-update'
    Steps 'disable-reenable' @(@{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator' }, @{ action='click'; id='hymt2.translator' })
    Translate 'v2-after-reenable'
    Steps 'disable-before-update' @(@{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator' })
    Import-Package 'disabled-broken-update' $BrokenUpdate '1.2.0'
    Steps 'first-activation-rollback' @(@{ action='click'; id='hymt2.translator' }, @{ action='wait'; id='hymt2.translator.package'; contains='1.1.0'; timeoutMs=30000 })
    Translate 'v2-after-disabled-update-rollback'
    if ($RealServiceEndpoint) {
        Steps 'real-service' @(
            @{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator.settings' },
            @{ action='set'; id='endpoint'; value=$RealServiceEndpoint }, @{ action='click'; id='connect' },
            @{ action='wait'; id='connection'; contains='已连接' }, @{ action='click'; id='settings.plugins' },
            @{ action='click'; id='hymt2.translator.open' }, @{ action='set'; id='input'; value='Hello world.' },
            @{ action='click'; id='translate' }, @{ action='wait'; id='status'; contains='完成' }, @{ action='screenshot' }
        )
    } else { $report.unverified += 'real Hy-MT2 service endpoint was not supplied' }
    Steps 'delayed-service' @(
        @{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator.settings' },
        @{ action='set'; id='endpoint'; value="http://127.0.0.1:$port/delay" }, @{ action='click'; id='connect' },
        @{ action='click'; id='settings.plugins' }, @{ action='click'; id='hymt2.translator.open' },
        @{ action='set'; id='input'; value='公开取消示例' }, @{ action='click'; id='translate' },
        @{ action='wait'; id='status'; contains='翻译中' }, @{ action='click'; id='settings.plugins' },
        @{ action='click'; id='hymt2.translator' }, @{ action='wait'; id='hymt2.translator.package'; contains='已停用' },
        @{ action='click'; id='hymt2.translator' }
    )
    Steps 'uninstall-during-ocr' @(
        @{ action='click'; id='hymt2.translator.ocr' }, @{ action='click'; id='hymt2.translator.remove' },
        @{ action='wait-absent'; id='hymt2.translator.package' }, @{ action='screenshot' }
    )
    Compare-FrozenHost
    $report.outcome = 'automated-passed-with-unverified-desktop-items'
} finally {
    if ($script:hostProcess -and !$script:hostProcess.HasExited) { $script:hostProcess.Kill($true); $script:hostProcess.WaitForExit() }
    if ($server -and !$server.HasExited) { $server.Kill($true); $server.WaitForExit() }
    $report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $evidence 'report.json') -Encoding utf8
}
if ($report.outcome -eq 'failed') { throw 'Installed-host acceptance failed.' }
Write-Output "Acceptance evidence: $evidence"
