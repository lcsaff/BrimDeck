[CmdletBinding()]
param([Parameter(Mandatory)][string]$HostDirectory, [switch]$Installer)
$ErrorActionPreference = 'Stop'
$hostBin = (Resolve-Path -LiteralPath $HostDirectory).Path
if (!(Test-Path -LiteralPath "$hostBin/BrimDeck.exe" -PathType Leaf)) { throw "Missing host: $hostBin" }
$temp = [IO.Directory]::CreateTempSubdirectory('brim-banner-test-').FullName
$install = Join-Path $temp 'installation'
$data = Join-Path $temp 'data with spaces'
$ledger = Join-Path $data 'notice-banners.json'
$appId = 'BrimDeck.RestoreTests.' + [Guid]::NewGuid().ToString('N')
$keyPath = 'Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\' + $appId
function Invoke-Recovery {
    $proc = Start-Process -FilePath "$install/BrimDeck.exe" -ArgumentList @('--restore-banners',('"' + $data + '"')) -WindowStyle Hidden -PassThru
    if (!$proc.WaitForExit(30000)) { $proc.Kill(); throw 'Recovery did not return' }
    return $proc.ExitCode
}
function Check([bool]$Condition, [string]$Label) {
    if (!$Condition) { throw $Label }
    Write-Output "PASS $Label"
}
function Test-Uninstaller {
    $repo = (Resolve-Path "$PSScriptRoot/../..").Path
    $iscc = & "$repo/scripts/Get-InnoSetup.ps1"
    $id = [Guid]::NewGuid().ToString().ToUpperInvariant()
    $name = "BrimDeck-RecoveryTest-$id"
    $registered = "HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/{$id}_is1"
    $target = Join-Path $temp $name
    & $iscc -q -nc '-dAppVersion=1.4.0' "-dSourceDir=$install" "-o$temp" "-dAppId=$id" "-dAppName=$name" `
        "-dDataDir=$data" "-dMutexPrefix=$name." "-dRunValue=$name" "-dAppUserModelId=$name" "-dPathValue=$name" "-dSensorsService=$name" '-dCompression=none' "$repo/installer/BrimDeck.iss"
    if ($LASTEXITCODE -ne 0) { throw 'Could not build recovery installer' }
    function Install-TestCopy {
        $p = Start-Process -FilePath "$temp/$name-1.4.0-Setup.exe" -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/CURRENTUSER',('/DIR="' + $target + '"')) -WindowStyle Hidden -PassThru -Wait
        if ($p.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$target/unins000.exe")) { throw 'Test install failed' }
    }
    function Uninstall-TestCopy {
        $p = Start-Process -FilePath "$target/unins000.exe" -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/DELETEUSERDATA') -WindowStyle Hidden -PassThru -Wait
        $deadline = [DateTime]::UtcNow.AddSeconds(60)
        while ((Test-Path $registered) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 250 }
        if ($p.ExitCode -ne 0 -or (Test-Path $registered)) { throw 'Test uninstall failed' }
    }
    try {
        Install-TestCopy
        Check ((Test-Path -LiteralPath "$target/BrimDeck.RestoreBanners.exe") -and !(Test-Path -LiteralPath "$target/plugins")) 'installer ships recovery with zero plugin packages'
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($keyPath)
        try { $key.SetValue('ShowBanner',0,[Microsoft.Win32.RegistryValueKind]::DWord) } finally { $key.Dispose() }
        [IO.File]::WriteAllText($ledger,(ConvertTo-Json @{Records=@(@{AppId=$appId;Previous=1})}))
        Uninstall-TestCopy
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($keyPath)
        try { Check ($key.GetValue('ShowBanner') -eq 1 -and !(Test-Path -LiteralPath $data)) 'uninstall restores Windows and removes completed data' } finally { $key.Dispose() }
        Install-TestCopy
        [void][IO.Directory]::CreateDirectory($data)
        [IO.File]::WriteAllText($ledger,'{broken')
        [IO.File]::WriteAllText("$ledger.bak",'broken backup')
        [IO.File]::WriteAllText("$data/unrelated.txt",'test data')
        Uninstall-TestCopy
        Check (([IO.File]::ReadAllText($ledger) -eq '{broken') -and ([IO.File]::ReadAllText("$ledger.bak") -eq 'broken backup') -and !(Test-Path -LiteralPath "$data/unrelated.txt")) 'uninstall retains both failed ledger files when deleting other data'
    }
    finally {
        if ((Test-Path $registered) -and (Test-Path -LiteralPath "$target/unins000.exe")) { Uninstall-TestCopy }
        Remove-ItemProperty -Path 'HKCU:/Environment' -Name $name -ErrorAction SilentlyContinue
    }
}
try {
    [void][IO.Directory]::CreateDirectory($install)
    [void][IO.Directory]::CreateDirectory($data)
    Get-ChildItem -LiteralPath $hostBin | Where-Object { $_.Name -notin @('plugins','BrimDeck.RestoreBanners.exe') } | Copy-Item -Destination $install -Recurse
    Check ((Invoke-Recovery) -ne 0) 'missing recovery executable returns failure'
    Copy-Item -LiteralPath "$hostBin/BrimDeck.RestoreBanners.exe" -Destination $install
    Check ((Invoke-Recovery) -eq 0) 'empty ledger returns success with zero plugins'
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($keyPath)
    try { $key.SetValue('ShowBanner',0,[Microsoft.Win32.RegistryValueKind]::DWord) } finally { $key.Dispose() }
    [IO.File]::WriteAllText($ledger,(ConvertTo-Json @{Records=@(@{AppId=$appId;Previous=1});Released=@()}))
    Check ((Invoke-Recovery) -eq 0) 'data directory with spaces is forwarded to the helper'
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($keyPath)
    try { Check ($key.GetValue('ShowBanner') -eq 1) 'recorded Windows banner restored' } finally { $key.Dispose() }
    Check (!(Test-Path -LiteralPath $ledger)) 'completed ledger removed'
    [IO.File]::WriteAllText($ledger,'{broken')
    [IO.File]::WriteAllText("$ledger.bak",'broken backup')
    Check ((Invoke-Recovery) -ne 0) 'unreadable ledger returns failure through the host'
    Check (([IO.File]::ReadAllText($ledger) -eq '{broken') -and ([IO.File]::ReadAllText("$ledger.bak") -eq 'broken backup')) 'failed ledger and backup preserved'
    if ($Installer) { Test-Uninstaller }
}
finally {
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($keyPath,$false)
    $actual = (Resolve-Path -LiteralPath $temp).Path
    if ($actual -eq $temp -and [IO.Path]::GetDirectoryName($actual) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($actual).StartsWith('brim-banner-test-')) {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
