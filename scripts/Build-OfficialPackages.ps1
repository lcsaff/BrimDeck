[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProjectsRoot,
    [Parameter(Mandatory)][string]$Stage,
    [Parameter(Mandatory)][string]$Configuration,
    [string]$PackageId,
    [string]$DotNetPath
)
$ErrorActionPreference = 'Stop'
if (!$DotNetPath) { $DotNetPath = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source }
function Get-FileDigest([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $sha.Dispose(); $stream.Dispose() }
}
$utf8 = [Text.UTF8Encoding]::new($false)
function Write-TextIfChanged([string]$Path, [string]$Value) {
    if (![IO.File]::Exists($Path) -or [IO.File]::ReadAllText($Path) -cne $Value) {
        [IO.File]::WriteAllText($Path, $Value, $utf8)
    }
}
function Test-RelativePath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or [IO.Path]::IsPathRooted($Path)) { return $false }
    foreach ($part in $Path.Split('/')) {
        if (!$part -or $part -match '[\\:;*?"<>|]|[. ]$' -or $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) { return $false }
    }
    return $true
}

$index = [ordered]@{}
$staged = [Collections.Generic.List[string]]::new()
[void][IO.Directory]::CreateDirectory($Stage)
foreach ($line in [IO.File]::ReadAllLines((Join-Path $ProjectsRoot 'official.txt'))) {
    $id = $line.Trim()
    if (!$id -or $id.StartsWith('#') -or ($PackageId -and $id -cne $PackageId)) { continue }
    if ($id -cnotmatch '^[a-z0-9]+([.-][a-z0-9]+)*$' -or $index.Contains($id)) { throw "Invalid or duplicate official plugin ID: $id" }
    $source = Join-Path $ProjectsRoot $id
    $description = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $source 'plugin.json') | ConvertFrom-Json
    if ($description.id -cne $id) { throw "Expected $id in $source/plugin.json" }
    $projects = @(Get-ChildItem -LiteralPath $source -File -Filter '*.csproj')
    if ($projects.Length -ne 1) { throw "Expected one plugin project in $source" }
    # The host may be publishing self-contained with a RID while these managed packages are
    # framework-dependent. Give their common project references their own assets and intermediates.
    $buildOutput = @(& $DotNetPath build $projects[0].FullName -c $Configuration --artifacts-path (Join-Path $Stage 'build') -t:Build -getProperty:TargetPath -v:q)
    if ($LASTEXITCODE -ne 0) { throw "Building $id failed: $($buildOutput -join [Environment]::NewLine)" }
    $binary = $buildOutput[-1].Trim()
    if (![IO.File]::Exists($binary)) { throw "Missing build output for $id ($binary)" }
    $out = [IO.Path]::GetDirectoryName($binary)
    $destination = Join-Path $Stage "plugins/$id"
    [void][IO.Directory]::CreateDirectory($destination)
    $files = [Collections.Generic.List[object]]::new()
    $paths = @($description.entryAssembly)
    if ($description.privateFiles) { $paths += @($description.privateFiles) }
    $external = @()
    if ($env:BRIMDECK_RELEASE_RESOURCES -and $description.releaseFiles) {
        $external = @($description.releaseFiles)
        $paths += $external
    }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($relative in $paths) {
        if (!(Test-RelativePath $relative) -or $relative -eq 'manifest.json' -or !$seen.Add($relative)) { throw "Invalid file in $($id): $relative" }
        $fileRoot = if ($external -contains $relative) { Join-Path $env:BRIMDECK_RELEASE_RESOURCES $id } else { $out }
        $file = Get-Item -LiteralPath (Join-Path $fileRoot $relative)
        $target = Join-Path $destination $relative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        $hash = (Get-FileDigest $file.FullName)
        if (![IO.File]::Exists($target) -or (Get-FileDigest $target) -ne $hash) {
            [IO.File]::Copy($file.FullName, $target, $true)
        }
        $record = [ordered]@{ path=$relative; sha256=$hash; length=$file.Length }
        if ($external -contains $relative) { $record.external = $true }
        $files.Add($record)
        $staged.Add("plugins/$id/$relative")
    }
    $plugin = $description | Select-Object -Property id,name,nameEn,version,minHostVersion,maxHostVersion,entryAssembly,entryType,contributionIds,dependencies,settingsAliases,dataPaths,backupFiles,backupCollections,credentialIds,credentialCollection
    $manifest = Join-Path $destination 'manifest.json'
    Write-TextIfChanged $manifest (ConvertTo-Json -InputObject ([ordered]@{ plugin=$plugin; files=$files.ToArray() }) -Depth 12 -Compress)
    $staged.Add("plugins/$id/manifest.json")
    $index.Add($id,[ordered]@{ digest=(Get-FileDigest $manifest); plugin=$plugin })
}
if ($PackageId -and !$index.Contains($PackageId)) { throw "Unknown official package: $PackageId" }
Write-TextIfChanged (Join-Path $Stage 'official.json') (ConvertTo-Json -InputObject $index -Depth 12 -Compress)
Write-TextIfChanged (Join-Path $Stage 'files.lst') ($staged -join [Environment]::NewLine)
