# Run with PowerShell 7 and the Windows x64 .NET 10 SDK. Supply a Release build directory.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HostDirectory,
    [int[]]$Monitor = @(1),
    [string]$OutputRoot = [IO.Path]::GetTempPath(),
    [switch]$ListDisplays
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$hostBin = (Resolve-Path -LiteralPath $HostDirectory).Path
if (!(Test-Path -LiteralPath "$hostBin/BrimDeck.dll") -or !(Test-Path -LiteralPath "$hostBin/BrimDeck.deps.json")) {
    throw "Missing compiled BrimDeck desktop host or dependency manifest in $hostBin"
}
if ($Monitor.Count -notin @(1,2) -or @($Monitor | Select-Object -Unique).Count -ne $Monitor.Count) { throw 'Choose one or two distinct monitor indices' }
$scratch = [IO.Directory]::CreateTempSubdirectory('brim-perf-probe-').FullName
$bin = [IO.Directory]::CreateDirectory("$scratch/host").FullName
$defaultData = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'BrimDeck'
$owner = [Guid]::NewGuid().ToString('N')
$fixture = Join-Path $repo 'docs/plans/official-plugins/fixtures/performance.json'
$probe = 'BrimDeck.PerformanceProbe'
$previousRoot = $env:DOTNET_ROOT
$previousX64Root = $env:DOTNET_ROOT_X64
function Check-Session {
    if (Get-Process BrimDeck -ErrorAction SilentlyContinue) { throw 'A BrimDeck instance is already running in this session' }
    $startup = [Microsoft.Win32.Registry]::GetValue('HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run','BrimDeck',$null)
    if ($startup) { throw 'Use a disposable Windows account without an existing BrimDeck startup registration' }
}
try {
    # Use only release binaries, runtime directories and packaged plugins. Never copy an installed user profile.
    Get-ChildItem -LiteralPath $hostBin -File | Where-Object { $_.Extension -in @('.dll','.exe') } | Copy-Item -Destination $bin
    foreach ($folder in Get-ChildItem -LiteralPath $hostBin -Directory) {
        if ($folder.Name -in @('plugins','runtimes') -or $folder.Name -cmatch '^[a-z]{2}(-[A-Za-z]+)?$') {
            Copy-Item -LiteralPath $folder.FullName -Destination $bin -Recurse
        }
    }
    dotnet build "$repo/tests/$probe/$probe.csproj" -c Release "-p:HostDirectory=$hostBin" --artifacts-path "$scratch/build" -o "$scratch/probe" -v:q
    if ($LASTEXITCODE -ne 0) { throw 'Probe build failed' }
    foreach ($ext in @('dll','exe')) { Copy-Item -LiteralPath "$scratch/probe/$probe.$ext" -Destination $bin }
    foreach ($ext in @('deps.json','runtimeconfig.json')) {
        Copy-Item -LiteralPath "$hostBin/BrimDeck.$ext" -Destination "$bin/$probe.$ext"
    }
    $exe = Join-Path $bin "$probe.exe"
    $sdk = @(dotnet --list-sdks | Where-Object { $_ -match '^10\..+ \[.+\]$' }) | Select-Object -Last 1
    if (!$sdk -or $sdk -notmatch '\[(.+)\]$') { throw 'A Windows x64 .NET 10 SDK is required' }
    $env:DOTNET_ROOT = Split-Path $Matches[1] -Parent
    $env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
    $info = & $exe inspect | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or !$info) { throw 'Could not inspect this host and its physical displays' }
    for ($i=0; $i -lt $info.Displays.Count; $i++) {
        $display = $info.Displays[$i]
        Write-Host "[$($i+1)] $($display.Name)  $($display.Width)x$($display.Height)  primary=$($display.Primary)"
    }
    if ($ListDisplays) { return }
    foreach ($index in $Monitor) {
        if ($index -lt 1 -or $index -gt $info.Displays.Count) { throw "Monitor $index is not connected" }
    }
    if ($info.Isolated -and !$info.Storage) { throw 'This build has only partial profile-directory isolation' }
    Check-Session
    if (!$info.Isolated -and (Test-Path -LiteralPath $defaultData)) {
        throw "Legacy BrimDeck uses $defaultData. Leave the existing directory in place and use a disposable Windows account."
    }
    $run = [IO.Directory]::CreateDirectory((Join-Path $OutputRoot "brim-performance-$owner")).FullName
    $inputText = [IO.File]::ReadAllText($fixture)
    if ($Monitor.Count -gt 1 -or !$info.Displays[$Monitor[0]-1].Primary) {
        # Edit only the display routing. Both panels use the same profile and show Agenda at position one.
        $settings = $inputText | ConvertFrom-Json -AsHashtable
        $settings.Display = 1
        $settings.DisplayMonitors = @($Monitor | ForEach-Object {
            $d = $info.Displays[$_-1]
            [ordered]@{ Id=$d.Id; Name=$d.Name; Profile=$null }
        })
        $inputText = ConvertTo-Json -InputObject $settings -Depth 100
    }
    $source = Get-Item -LiteralPath "$hostBin/BrimDeck.dll"
    $info | Select-Object Isolated,Storage,Runtime,Processors,OS,@{n='Version';e={$source.VersionInfo.ProductVersion}},
        @{n='HostSha256';e={(Get-FileHash -LiteralPath $source.FullName).Hash}},
        @{n='InputSha256';e={(Get-FileHash -LiteralPath $fixture).Hash}},@{n='Panels';e={$Monitor.Count}},
        @{n='Selected';e={@($Monitor | ForEach-Object { $info.Displays[$_-1] | Select-Object Name,Primary,Width,Height,Refresh })}} |
        ConvertTo-Json -Depth 6 | Set-Content "$run/environment.json" -Encoding utf8
    $results = @{ First = [Collections.Generic.List[object]]::new(); Daily = [Collections.Generic.List[object]]::new() }
    for ($round=1; $round -le 3; $round++) {
        Check-Session
        $data = if ($info.Isolated) { "$scratch/data-$round" } else { $defaultData }
        # New-Item without -Force also refuses a concurrent first start's folder.
        New-Item -ItemType Directory -Path $data | Out-Null
        [IO.File]::WriteAllText((Join-Path $data '.brimdeck-probe'),$owner)
        try {
            [IO.File]::WriteAllText((Join-Path $data 'settings.json'),$inputText)
            foreach ($phase in 'First','Daily') {
                Check-Session
                $stdout = "$run/round-$round-$phase.json"
                $stderr = "$run/round-$round-$phase.err"
                $arguments = @('measure',('"' + $data + '"'),$owner,$Monitor.Count)
                $p = Start-Process -FilePath $exe -ArgumentList $arguments -PassThru -WindowStyle Hidden -WorkingDirectory $bin -RedirectStandardOutput $stdout -RedirectStandardError $stderr
                if (!$p.WaitForExit(90000)) { $p.Kill(); $p.WaitForExit(); throw "Round $round ($phase) timed out" }
                if ($p.ExitCode -ne 0) { throw "Round $round ($phase) failed. See $stderr" }
                $sample = Get-Content -LiteralPath $stdout -Raw | ConvertFrom-Json
                $results[$phase].Add($sample)
                $sample | Out-Host
            }
        }
        finally {
            if (!$info.Isolated) {
                $actual = (Resolve-Path -LiteralPath $data).Path
                if ($actual -ne [IO.Path]::GetFullPath($defaultData) -or [IO.File]::ReadAllText((Join-Path $actual '.brimdeck-probe')) -cne $owner) {
                    throw 'Unrecognized data directory. The runner left it in place.'
                }
                Move-Item -LiteralPath $actual -Destination "$scratch/data-$round"
            }
        }
    }
    $summary = foreach ($phase in 'First','Daily') {
        $stats = [ordered]@{ Phase = $phase }
        foreach ($metric in 'StartupIdleMs','CPU','WSMinMiB','WSMaxMiB','FirstRenderingCallbackMs','FirstAgendaFrameMs') {
            $samples = @($results[$phase] | ForEach-Object { $_.$metric })
            $stats[$metric] = [ordered]@{ Samples = $samples; Median = ($samples | Sort-Object)[1] }
        }
        $stats['AllAgendaFramesWithin234Ms'] = @($results[$phase] | Where-Object FirstAgendaFrameMs -GT 234).Count -eq 0
        $stats
    }
    $summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$run/summary.json" -Encoding utf8
    Write-Host "Results in $run"
}
finally {
    $env:DOTNET_ROOT = $previousRoot
    $env:DOTNET_ROOT_X64 = $previousX64Root
    $actual = (Resolve-Path -LiteralPath $scratch).Path
    if ($actual -eq $scratch -and [IO.Path]::GetDirectoryName($actual) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($actual).StartsWith('brim-perf-probe-')) {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
