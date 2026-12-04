[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-(alpha|beta)\.\d+)?$')][string]$Version,
    [string]$ReleaseNotes,
    [string]$OutputDirectory = 'artifacts/releases'
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'ReleaseNotes.ps1')
. (Join-Path $PSScriptRoot 'PortablePackage.ps1')
Push-Location $projectRoot
try {
    if (!$ReleaseNotes) { $ReleaseNotes = "releases/$Version.md" }
    $notesPath = (Resolve-Path -LiteralPath $ReleaseNotes).Path
    $outputPath = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $projectRoot $OutputDirectory }))
    $publishPath = Join-Path $projectRoot ".artifacts/release-build/$Version-$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Force -Path $publishPath, $outputPath | Out-Null
    $intermediates = "$publishPath-build"
    # Each version gets a clean output folder, so files of an earlier release never end up in this one.
    if(@(Get-ChildItem -LiteralPath $outputPath -Force).Count){throw 'Release output must be a new empty directory.'}
    # The sensor service is not in the installer: BrimDeck downloads it from this release when the user turns enhanced sensors on,
    # and accepts it only if it matches the SHA-256 written into BrimDeck here (Native.SensorSetup).
    $sensorsPath = "$publishPath-sensors"
    dotnet publish --artifacts-path $intermediates src/BrimDeck.Sensors/BrimDeck.Sensors.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true -o $sensorsPath
    if ($LASTEXITCODE -ne 0) { throw 'Sensor service publish failed.' }
    $sensors = Copy-Item -LiteralPath (Join-Path $sensorsPath 'BrimDeck.Sensors.exe') -Destination $outputPath -PassThru
    $sensorsSha256 = (Get-FileHash -LiteralPath $sensors.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $releaseResources = "$publishPath-resources"
    # Independent packages include their Windows client as a single executable, usable after ZIP import.
    foreach ($client in @(
        @{ Project = 'src/BrimDeck.Notify/BrimDeck.Notify.csproj'; Plugin = 'brimdeck.notices' },
        @{ Project = 'src/BrimDeck.Cli/BrimDeck.Cli.csproj'; Plugin = 'brimdeck.agent' },
        @{ Project = 'plugins/brimdeck.music/Setup/BrimDeck.Music.Setup.csproj'; Plugin = 'brimdeck.music' }
    )) {
        $helperFolder = Join-Path $releaseResources "$($client.Plugin)/helpers"
        dotnet publish --artifacts-path $intermediates $client.Project -c Release -r win-x64 --self-contained true -p:Version=$Version -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true -o $helperFolder
        if ($LASTEXITCODE -ne 0) { throw "Windows CLI publish failed for $($client.Plugin)." }
    }
    $monitorResources = Join-Path $releaseResources 'brimdeck.monitor/helpers'
    dotnet publish --artifacts-path $intermediates plugins/brimdeck.monitor/Setup/BrimDeck.Monitor.Setup.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -p:SensorsSha256=$sensorsSha256 -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true -o $monitorResources
    if ($LASTEXITCODE -ne 0) { throw 'Monitor setup helper publish failed.' }
    $monitorSetupHash = (Get-FileHash -LiteralPath (Join-Path $monitorResources 'BrimDeck.Monitor.Setup.exe') -Algorithm SHA256).Hash
    # The WSL agent: one trimmed Linux file per processor and C library, copied into a distribution only when the user switches
    # it on for dynamic notices. BrimDeck picks wsl\<rid>\brimdeck-agent by what the distribution runs (WslPlatform.Rids).
    foreach ($rid in 'linux-x64', 'linux-arm64', 'linux-musl-x64', 'linux-musl-arm64') {
        $agentPath = Join-Path $releaseResources "brimdeck.notices/wsl/$rid"
        dotnet publish --artifacts-path $intermediates src/BrimDeck.WslAgent/BrimDeck.WslAgent.csproj -c Release -r $rid -p:Version=$Version -o $agentPath
        if ($LASTEXITCODE -ne 0) { throw "WSL agent publish failed ($rid)." }
        # Only the agent itself is shipped; the protocol library's symbols are left out.
        Get-ChildItem -LiteralPath $agentPath -File | Where-Object Name -ne 'brimdeck-agent' | Remove-Item
    }
    $previousResources = $env:BRIMDECK_RELEASE_RESOURCES
    try {
        $env:BRIMDECK_RELEASE_RESOURCES = $releaseResources
        $officialStage = "$publishPath-packages"
        & (Join-Path $PSScriptRoot 'Build-OfficialPackages.ps1') -ProjectsRoot (Join-Path $projectRoot 'plugins') -Stage $officialStage -Configuration Release
        $catalog = Join-Path $officialStage 'official.json'
        dotnet publish --artifacts-path $intermediates src/BrimDeck/BrimDeck.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version "-p:OfficialCatalogFile=$catalog" -p:PublishSingleFile=false -o $publishPath
        if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }
        # Compose the full installer and offline distribution from the independently built files.
        foreach ($relative in [IO.File]::ReadLines((Join-Path $officialStage 'files.lst'))) {
            $target = Join-Path $publishPath $relative
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
            [IO.File]::Copy((Join-Path $officialStage $relative), $target, $true)
        }
    }
    finally { $env:BRIMDECK_RELEASE_RESOURCES = $previousResources }
    $iscc = & (Join-Path $PSScriptRoot 'Get-InnoSetup.ps1')
    & $iscc -qp "-dAppVersion=$Version" "-dSourceDir=$publishPath" "-dMonitorSetupHash=$monitorSetupHash" "-o$outputPath" installer/BrimDeck.iss
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
    $installer = Get-Item -LiteralPath (Join-Path $outputPath "BrimDeck-$Version-Setup.exe")
    $portable = New-PortablePackage -SourceDir $publishPath -Destination (Join-Path $outputPath "BrimDeck-$Version-Portable-x64.zip")
    New-PortablePackage -SourceDir $publishPath -Destination (Join-Path $outputPath "BrimDeck-$Version-Core-x64.zip") -CoreOnly | Out-Null
    foreach ($package in Get-ChildItem -Directory -LiteralPath (Join-Path $publishPath 'plugins')) {
        $destination = Join-Path $outputPath "$($package.Name)-$Version.zip"
        [IO.Compression.ZipFile]::CreateFromDirectory($package.FullName, $destination)
    }
    # The app reads update.json from the latest release and verifies the package against it before using it. file, size and
    # sha256 describe the installer, as every installed version expects; portable describes the zip for portable copies.
    $manifest = [ordered]@{
        version = $Version
        notes = Read-ReleaseNotes $notesPath
        file = $installer.Name
        size = $installer.Length
        sha256 = (Get-FileHash -LiteralPath $installer.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        portable = [ordered]@{
            file = $portable.Name
            size = $portable.Length
            sha256 = (Get-FileHash -LiteralPath $portable.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    [IO.File]::WriteAllText((Join-Path $outputPath 'update.json'), ($manifest | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
    # Keep author tooling separate from the user installation, but attach it to the same release.
    $sdkOutput = "$publishPath-sdk-attachment"
    & (Join-Path $PSScriptRoot 'Publish-PluginSdk.ps1') -OutputDirectory $sdkOutput
    Get-ChildItem -LiteralPath $sdkOutput -Filter 'BrimDeck-*.zip' -File | Copy-Item -Destination $outputPath
    Get-ChildItem -LiteralPath $outputPath -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
    } | Set-Content -LiteralPath (Join-Path $outputPath 'SHA256SUMS.txt') -Encoding utf8
    Write-Output "Release artifacts: $outputPath"
    Write-Output "Published application for validation: $publishPath"
}
finally { Pop-Location }
