[CmdletBinding()]
param([Parameter(Mandatory)][string]$ReleaseDirectory, [Parameter(Mandatory)][string]$Out, [string]$SdkDirectory)
$ErrorActionPreference = 'Stop'
$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$destination = [IO.Path]::GetFullPath($Out)
if ((Test-Path -LiteralPath $destination) -and @(Get-ChildItem -LiteralPath $destination -Force).Count) { throw 'Baseline output must be a new empty directory.' }
[void][IO.Directory]::CreateDirectory("$destination/original")
$files = @(Get-ChildItem -LiteralPath $release -File | Sort-Object Name | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination "$destination/original"
    $copy = Get-Item -LiteralPath (Join-Path "$destination/original" $_.Name)
    $copy.IsReadOnly = $true
    @{ path = $_.Name; length = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
})
$portable = @(Get-ChildItem -LiteralPath $release -Filter '*-Portable-x64.zip')
if ($portable.Count -ne 1) { throw 'Expected one complete portable release archive.' }
$zip = [IO.Compression.ZipFile]::OpenRead($portable[0].FullName)
try {
    $installed = @($zip.Entries | Where-Object Name | Sort-Object FullName | ForEach-Object {
        $input = $_.Open()
        try { $hash = [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($input)) } finally { $input.Dispose() }
        @{ path = ($_.FullName -replace '^[^/]+/', ''); length = $_.Length; sha256 = $hash }
    })
} finally { $zip.Dispose() }
$sdkMetadata = if ($SdkDirectory) { Get-Content (Join-Path $SdkDirectory 'sdk/sdk.json') -Raw | ConvertFrom-Json } else { $null }
$manifest = [ordered]@{
    sourceCommit = (git -C (Join-Path $PSScriptRoot '../..') rev-parse HEAD)
    dirty = [bool](git -C (Join-Path $PSScriptRoot '../..') status --porcelain --untracked-files=no)
    os = [Environment]::OSVersion.VersionString
    sdk = $sdkMetadata
    releaseFiles = $files
    installedFiles = $installed
    writableLocations = @('plugin-store/', '%LOCALAPPDATA%/BrimDeck/', 'the explicit --data-directory profile', 'logs outside the release directory')
}
$manifest | ConvertTo-Json -Depth 10 | Set-Content "$destination/baseline.json" -Encoding utf8
Write-Output "Frozen release: $destination"
