[CmdletBinding()]
param([string]$DotNet = 'dotnet')
$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$stage = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('BrimDeck-business-' + [Guid]::NewGuid().ToString('N')))).FullName

function Build-Host {
    & $DotNet build (Join-Path $stage 'tests/BrimDeck.IslandChecks') -c Release -p:Platform=x64 --nologo -v:q
    if ($LASTEXITCODE) { throw "Fixture host build failed ($LASTEXITCODE)." }
}

function Test-Host([string]$Mode) {
    $assembly = Get-ChildItem -LiteralPath (Join-Path $stage 'tests/BrimDeck.IslandChecks/bin') -Recurse -Filter BrimDeck.IslandChecks.dll |
        Select-Object -First 1
    & $DotNet $assembly.FullName business $Mode (Join-Path $stage 'user-data')
    if ($LASTEXITCODE) { throw "$Mode check failed ($LASTEXITCODE)." }
}

try {
    # The checked-out host and build inputs stay identical in both builds. Only the temporary plugin directory and official list change.
    $files = @(& git -C $repository -c core.quotepath=false ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE) { throw 'Unable to enumerate repository inputs.' }
    foreach ($relative in $files) {
        $source = Join-Path $repository $relative
        if (![IO.File]::Exists($source)) { continue }
        $target = Join-Path $stage $relative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy($source, $target)
    }
    $package = Join-Path $stage 'plugins/brimdeck.counter'
    Copy-Item -Recurse -LiteralPath (Join-Path $stage 'tests/OfficialBusinessFixture/brimdeck.counter') -Destination $package
    $list = Join-Path $stage 'plugins/official.txt'
    [IO.File]::WriteAllLines($list, @('brimdeck.counter'))
    Build-Host
    Test-Host install
    Test-Host restart
    [IO.File]::WriteAllText($list, '')
    Build-Host
    Test-Host remove
}
finally {
    $actual = (Resolve-Path $stage).Path
    if ([IO.Path]::GetDirectoryName($actual).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        [IO.Path]::GetFileName($actual) -match '^BrimDeck-business-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
