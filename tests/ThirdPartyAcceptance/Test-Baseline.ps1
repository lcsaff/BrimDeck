param(
    [string]$DotNet = 'dotnet',
    [string]$EvidenceDirectory = (Join-Path $PSScriptRoot '../../.artifacts/third-party-baseline')
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
[void][IO.Directory]::CreateDirectory($EvidenceDirectory)
$evidence = (Resolve-Path $EvidenceDirectory).Path
$sdk = & $DotNet --version
$sdkExit = $LASTEXITCODE
$report = [ordered]@{
    commit = (git -C $root rev-parse HEAD)
    sdk = "$sdk"
    sdkExit = $sdkExit
    os = [Environment]::OSVersion.VersionString
    architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    commands = @()
    outcome = 'environment-missing'
}
try {
    if ($sdkExit -ne 0 -or $sdk -notmatch '^10\.' -or $report.architecture -ne 'X64') {
        throw 'Baseline requires the selected .NET 10 SDK on Windows x64.'
    }
    $sdkDirectory = Split-Path (Get-Command $DotNet).Source -Parent
    $env:PATH = "$sdkDirectory;$env:PATH"
    if (Test-Path (Join-Path $sdkDirectory 'sdk')) {
        $env:DOTNET_ROOT = $sdkDirectory
        $env:DOTNET_ROOT_X64 = $sdkDirectory
    }
    Push-Location $root
    try {
        $checks = @(
            @{ name = 'build'; args = @('build', 'BrimDeck.sln', '-c', 'Release') },
            @{ name = 'plugin-host'; args = @('run', '--project', 'tests/BrimDeck.PluginHostTests', '-c', 'Release') },
            @{ name = 'official-packages'; args = @('run', '--project', 'tests/BrimDeck.OfficialPackageTests', '-c', 'Release') }
        )
        foreach ($check in $checks) {
            $arguments = $check.args
            $log = Join-Path $evidence ($check.name + '.log')
            & $DotNet @arguments *> $log
            $code = $LASTEXITCODE
            $report.commands += @{ command = "dotnet $($arguments -join ' ')"; exitCode = $code; log = $log; summary = @(Get-Content $log -Tail 12) }
        }
    } finally { Pop-Location }
    $report.outcome = if (@($report.commands | Where-Object exitCode -ne 0).Count) { 'baseline-regression' } else { 'passed' }
} finally {
    $report | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $evidence 'baseline.json') -Encoding utf8
}
if ($report.outcome -ne 'passed') { throw "Baseline failed: $($report.outcome). See $evidence" }
