[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    [Parameter(Mandatory)][string]$HarnessDirectory,
    [string]$DotNetPath = 'dotnet',
    [string]$BaselineReleaseDirectory,
    [string]$EvidenceDirectory,
    [switch]$ClockOnly,
    [switch]$KeepOpen
)
$ErrorActionPreference = 'Stop'
$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$harness = (Resolve-Path -LiteralPath $HarnessDirectory).Path
$repo = Split-Path $PSScriptRoot -Parent
$work = Join-Path $repo ".artifacts/modular-check-$([guid]::NewGuid().ToString('N'))"
$version = (Get-Content -LiteralPath (Join-Path $release 'update.json') -Raw | ConvertFrom-Json).version
$coreZip = Join-Path $release "BrimDeck-$version-Core-x64.zip"
$testAssembly = 'BrimDeck.IslandChecks.dll'
function Add-Harness([string]$coreDirectory) {
    Copy-Item -LiteralPath (Join-Path $harness $testAssembly) -Destination $coreDirectory
    Copy-Item -LiteralPath (Join-Path $coreDirectory 'BrimDeck.deps.json') -Destination (Join-Path $coreDirectory 'BrimDeck.IslandChecks.deps.json')
}
function Invoke-Harness([string]$coreDirectory, [string]$mode, [string]$packageDirectory, [string]$dataDirectory, [string]$recordDirectory) {
    $arguments = @($mode, $packageDirectory, $dataDirectory)
    if ($mode.StartsWith('clock-')) { $arguments += $recordDirectory }
    $env:BRIMDECK_TEST_SCREENSHOTS = $recordDirectory
    & $DotNetPath exec --runtimeconfig (Join-Path $coreDirectory 'BrimDeck.runtimeconfig.json') `
        --depsfile (Join-Path $coreDirectory 'BrimDeck.IslandChecks.deps.json') (Join-Path $coreDirectory $testAssembly) @arguments 2>&1 |
        Tee-Object -FilePath (Join-Path $recordDirectory "$mode.log")
    if ($LASTEXITCODE -ne 0) { throw "Modular verification failed in $mode ($LASTEXITCODE)." }
}
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($coreZip, $work)
    $core = Join-Path $work 'BrimDeck'
    if (!(Test-Path -LiteralPath (Join-Path $core 'BrimDeck.core')) -or (Test-Path -LiteralPath (Join-Path $core 'plugins'))) {
        throw 'The core distribution must start with an empty package source.'
    }
    $full = [IO.Compression.ZipFile]::OpenRead((Join-Path $release "BrimDeck-$version-Portable-x64.zip"))
    try {
        $binary = $full.GetEntry('BrimDeck/BrimDeck.dll').Open()
        try { $fullHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($binary)) }
        finally { $binary.Dispose() }
        if ($fullHash -ne (Get-FileHash (Join-Path $core 'BrimDeck.dll')).Hash) { throw 'The editions contain different hosts.' }
        $reader = [IO.StreamReader]::new($full.GetEntry('BrimDeck/BrimDeck.full-only').Open())
        try {
            while ($null -ne ($name = $reader.ReadLine())) {
                if (Test-Path -LiteralPath (Join-Path $core $name)) { throw "Full-edition CLI present in core: $name" }
            }
        } finally { $reader.Dispose() }
    } finally { $full.Dispose() }
    $expected = @(Get-Content (Join-Path $repo 'plugins/official.txt') | ForEach-Object { $_.Trim() } | Where-Object { $_ -and !$_.StartsWith('#') })
    $deps = Get-Content (Join-Path $core 'BrimDeck.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $framework = @(foreach ($target in $deps.targets.Values) {
        foreach ($library in $target.GetEnumerator()) {
            if ($library.Key -like 'runtimepack.Microsoft.*.App.Runtime.*') { $library.Value.runtime.Keys }
        }
    })
    foreach ($id in $expected) {
        $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $release "$id-$version.zip"))
        try {
            $reader = [IO.StreamReader]::new($archive.GetEntry('manifest.json').Open())
            try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
            $listed = @('manifest.json') + @($manifest.files.path)
            if ($manifest.plugin.id -cne $id -or (Compare-Object $listed @($archive.Entries.FullName) -CaseSensitive)) {
                throw "Unexpected package contents in $id"
            }
            foreach ($file in $manifest.files) {
                if ($file.path -notin $framework -and (Test-Path -LiteralPath (Join-Path $core $file.path))) {
                    throw "Plugin payload $id/$($file.path) is embedded in the core folder."
                }
            }
        } finally { $archive.Dispose() }
    }
    # Run the WPF application's normal startup and manager using the assemblies and catalog
    # extracted from the delivered core. The harness is the only extra executable assembly.
    Add-Harness $core
    $records = [IO.Directory]::CreateDirectory($(if ($EvidenceDirectory) { $EvidenceDirectory } else { Join-Path $work 'evidence' })).FullName
    Write-Output "Core SHA-256 $((Get-FileHash (Join-Path $core 'BrimDeck.dll')).Hash)"
    $modes = @('fresh', 'legacy')
    if ($BaselineReleaseDirectory) {
        $baseline = (Resolve-Path -LiteralPath $BaselineReleaseDirectory).Path
        $oldVersion = (Get-Content -LiteralPath (Join-Path $baseline 'update.json') -Raw | ConvertFrom-Json).version
        $oldExtract = Join-Path $work 'baseline'
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $baseline "BrimDeck-$oldVersion-Core-x64.zip"), $oldExtract)
        $oldCore = Join-Path $oldExtract 'BrimDeck'
        Add-Harness $oldCore
        $baselineRecords = [IO.Directory]::CreateDirectory((Join-Path $records 'baseline')).FullName
        Invoke-Harness $oldCore 'clock-baseline' $baseline (Join-Path $work 'baseline-data') $baselineRecords
        $modes += 'upgrade'
    }
    foreach ($origin in $modes) {
        $data = [IO.Directory]::CreateDirectory((Join-Path $work "clock-data-$origin")).FullName
        $evidence = [IO.Directory]::CreateDirectory((Join-Path $records $origin)).FullName
        if ($origin -eq 'legacy') {
            Copy-Item -LiteralPath (Join-Path $repo 'docs/plans/official-plugins/fixtures/profiles.brimbackup') -Destination $evidence
        } elseif ($origin -eq 'upgrade') {
            Copy-Item -LiteralPath (Join-Path $baselineRecords 'modular-settings.json') -Destination $evidence
            Copy-Item -LiteralPath (Join-Path $evidence 'modular-settings.json') -Destination (Join-Path $data 'settings.json')
        }
        foreach ($mode in "clock-$origin", 'clock-disabled', 'clock-reinstalled') {
            Invoke-Harness $core $mode $release $data $evidence
        }
        Copy-Item -LiteralPath (Join-Path $data 'settings.json') -Destination (Join-Path $evidence 'restarted-settings.json')
        if ($origin -eq 'upgrade') {
            $rollback = [IO.Directory]::CreateDirectory((Join-Path $work 'clock-data-rollback')).FullName
            $expectedBackup = (Get-FileHash -LiteralPath (Join-Path $baselineRecords 'modular-settings.json')).Hash
            $saved = @(Get-ChildItem -LiteralPath $data -Filter 'settings.before-plugins-*.json' | Where-Object {
                (Get-FileHash -LiteralPath $_.FullName).Hash -eq $expectedBackup
            })
            if ($saved.Count -ne 1) { throw 'Could not identify the original configuration for rollback.' }
            Copy-Item -LiteralPath $saved[0].FullName -Destination (Join-Path $rollback 'settings.json')
            Invoke-Harness $oldCore 'clock-rollback' $baseline $rollback $evidence
        }
    }
    if (!$ClockOnly) {
        $restart = if ($KeepOpen) { 'preview-zips' } else { 'restart-zips' }
        foreach ($mode in 'release-zips', $restart) {
            Invoke-Harness $core $mode $release (Join-Path $work 'data') $records
        }
    }
} finally {
    $parent = [IO.Path]::GetFullPath((Join-Path $repo '.artifacts'))
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($work)) -eq $parent -and (Test-Path -LiteralPath $work)) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
