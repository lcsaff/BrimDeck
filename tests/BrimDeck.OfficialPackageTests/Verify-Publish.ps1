# Reuse one publish directory to exercise the SDK's removal of files from the previous release.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
. "$repo/scripts/PortablePackage.ps1"
$temp = [IO.Directory]::CreateTempSubdirectory('brim-package-test-').FullName
$output = Join-Path $temp 'publish'
$empty = Join-Path $temp 'empty'
$project = Join-Path $PSScriptRoot 'BrimDeck.OfficialPackageTests.csproj'
function Publish-TestPackages([string]$Root) {
    dotnet publish $project -c Release --no-self-contained "-p:OfficialPluginsRoot=$Root" --artifacts-path "$temp/build" -o $output -v:q
    if ($LASTEXITCODE -ne 0) { throw 'Publishing fixture failed' }
}
function Check-Zip([int]$Expected) {
    $path = Join-Path $temp 'portable.zip'
    $null = New-PortablePackage -SourceDir $output -Destination $path
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        $items = @($zip.Entries | Where-Object { $_.FullName.StartsWith('BrimDeck/plugins/') })
        if ($items.Count -ne $Expected) { throw "Unexpected plugin entries in portable ZIP: $($items.Count)" }
        $reader = [IO.StreamReader]::new($zip.GetEntry('BrimDeck/BrimDeck.portable').Open())
        try { $listed = @($reader.ReadToEnd().Split([char]10) | Where-Object { $_.StartsWith('plugins\') }) }
        finally { $reader.Dispose() }
        if ($listed.Count -ne $Expected) { throw "Unexpected plugin entries in portable update file list: $($listed.Count)" }
    }
    finally { $zip.Dispose() }
}
try {
    Publish-TestPackages "$PSScriptRoot/Packages"
    & "$output/BrimDeck.OfficialPackageTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Packaged plugin checks failed' }
    Check-Zip 6
    [void][IO.Directory]::CreateDirectory($empty)
    [IO.File]::WriteAllText("$empty/official.txt",'')
    Publish-TestPackages $empty
    if (@(Get-ChildItem "$output/plugins" -File -Recurse -ErrorAction SilentlyContinue).Count -ne 0) { throw 'Removed package left files behind' }
    Check-Zip 0
    Write-Output 'PASS published plugins, portable ZIP and update list match before and after removal'
}
finally {
    $actual = (Resolve-Path -LiteralPath $temp).Path
    if ($actual -eq $temp -and [IO.Path]::GetDirectoryName($actual) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($actual).StartsWith('brim-package-test-')) {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
