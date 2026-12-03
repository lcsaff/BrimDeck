[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BaselineHostDirectory,
    [Parameter(Mandatory)][string]$CandidateHostDirectory
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$iscc = & "$repo/scripts/Get-InnoSetup.ps1"
$temp = [IO.Directory]::CreateTempSubdirectory('BrimDeck-upgrade-test-').FullName
$id = [guid]::NewGuid().ToString().ToUpperInvariant()
$name = "BrimDeck-UpgradeTest-$id"
$target = Join-Path $temp $name
$data = Join-Path $temp 'data'
$registration = "HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/{$id}_is1"
function Install-Copy([string]$Source, [string]$Build, [string]$Type = 'full') {
    $out = [IO.Directory]::CreateDirectory((Join-Path $temp $Build)).FullName
    $sourcePath = (Resolve-Path -LiteralPath $Source).Path
    & $iscc -q -nc '-dAppVersion=1.4.0-alpha.2' "-dSourceDir=$sourcePath" "-o$out" "-dAppId=$id" "-dAppName=$name" `
        "-dDataDir=$data" "-dMutexPrefix=$name." "-dRunValue=$name" "-dAppUserModelId=$name" "-dPathValue=$name" "-dSensorsService=$name" '-dCompression=none' "$repo/installer/BrimDeck.iss"
    if ($LASTEXITCODE) { throw "Cannot build isolated installer for $Build" }
    $setup = Get-ChildItem -LiteralPath $out -File -Filter '*-Setup.exe' | Select-Object -First 1
    $process = Start-Process -FilePath $setup.FullName -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/CURRENTUSER',"/TYPE=$Type",('/DIR="' + $target + '"')) -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$target/unins000.exe")) {
        throw "Installer for $Build exited with code $($process.ExitCode). Expected uninstaller in $target."
    }
}
try {
    Install-Copy $BaselineHostDirectory old
    if ((Get-FileHash "$target/BrimDeck.dll").Hash -ne (Get-FileHash "$BaselineHostDirectory/BrimDeck.dll").Hash) { throw 'Baseline payload mismatch' }
    Write-Output 'PASS installed the baseline desktop'
    [void][IO.Directory]::CreateDirectory($data)
    Copy-Item -LiteralPath "$repo/docs/plans/official-plugins/fixtures/settings.json" -Destination "$data/settings.json"
    $before = (Get-FileHash "$data/settings.json").Hash
    Install-Copy $CandidateHostDirectory candidate
    if ((Get-FileHash "$target/BrimDeck.dll").Hash -ne (Get-FileHash "$CandidateHostDirectory/BrimDeck.dll").Hash) { throw 'New host was not installed' }
    if ($before -ne (Get-FileHash "$data/settings.json").Hash) { throw 'Installer overwrote the existing settings' }
    Write-Output 'PASS same-version upgrade replaced the host and preserved the original settings'
    $expected = Get-ChildItem -LiteralPath "$CandidateHostDirectory/plugins" -File -Recurse
    $installed = Get-ChildItem -LiteralPath "$target/plugins" -File -Recurse
    if ($expected.Count -ne $installed.Count) { throw 'Unexpected installed package file count' }
    foreach ($file in $expected) {
        $relative = [IO.Path]::GetRelativePath($CandidateHostDirectory, $file.FullName)
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $target $relative)).Hash) { throw "Package mismatch: $relative" }
    }
    Write-Output "PASS all $($expected.Count) official package files match the release"
    $fullHost = (Get-FileHash "$target/BrimDeck.dll").Hash
    Install-Copy $CandidateHostDirectory hostonly hostonly
    if ((Get-FileHash "$target/BrimDeck.dll").Hash -ne $fullHost -or
        @(Get-ChildItem -LiteralPath "$target/plugins" -File -Recurse -ErrorAction SilentlyContinue).Count -ne 0) {
        throw 'Host-only installation differs from the release host or contains official packages'
    }
    Write-Output 'PASS host-only setup installs the same host with no package source'
} finally {
    if (Test-Path -LiteralPath "$target/unins000.exe") {
        $process = Start-Process -FilePath "$target/unins000.exe" -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/DELETEUSERDATA') -WindowStyle Hidden -PassThru -Wait
        $deadline = [datetime]::UtcNow.AddSeconds(60)
        while ((Test-Path -LiteralPath $registration) -and [datetime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 250 }
        if ($process.ExitCode -ne 0 -or (Test-Path -LiteralPath $registration)) { throw "Test uninstall failed; isolated directory $temp" }
    }
    if (Test-Path -LiteralPath $registration) { throw "Test installation still registered. Preserved its uninstaller in $temp." }
    $actual = (Resolve-Path -LiteralPath $temp).Path
    if ([IO.Path]::GetDirectoryName($actual) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($actual).StartsWith('BrimDeck-upgrade-test-')) {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
