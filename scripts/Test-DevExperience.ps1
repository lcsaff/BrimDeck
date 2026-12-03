[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HostDirectory,
    [Parameter(Mandatory)][string]$HarnessDirectory,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [string]$DotNetPath = 'dotnet',
    [string[]]$Modes = @('toolbar-integration', 'notice-questions', 'notice-focus', 'notice-addon-host',
        'full-settings-render', 'settings-lifecycle', 'settings-navigation-search', 'theme-parity', 'music-render', 'attention-render',
        'panel-render', 'search-motion-render', 'prompt-motion-render', 'prompt-lease', 'native-wheel')
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$hostPath = (Resolve-Path -LiteralPath $HostDirectory).Path
$harnessPath = (Resolve-Path -LiteralPath $HarnessDirectory).Path
$evidence = [IO.Directory]::CreateDirectory($EvidenceDirectory).FullName
$stage = Join-Path $repo ".artifacts/dev-experience-$([guid]::NewGuid().ToString('N'))"
$results = [Collections.Generic.List[object]]::new()
Push-Location $repo
try {
    Copy-Item -LiteralPath $hostPath -Destination $stage -Recurse
    Copy-Item -LiteralPath (Join-Path $harnessPath 'BrimDeck.IslandChecks.dll') -Destination $stage
    # PluginHost reads the entry assembly's manifest to distinguish runtime-pack DLLs from private business DLLs.
    Copy-Item -LiteralPath (Join-Path $stage 'BrimDeck.deps.json') -Destination (Join-Path $stage 'BrimDeck.IslandChecks.deps.json')
    $hostHash = (Get-FileHash -LiteralPath (Join-Path $stage 'BrimDeck.dll')).Hash
    foreach ($mode in $Modes) {
        $output = [IO.Directory]::CreateDirectory((Join-Path $evidence $mode)).FullName
        $log = Join-Path $evidence "$mode.log"
        $arguments = @($mode)
        if ($mode -notin @('prompt-lease', 'native-wheel')) { $arguments += $hostPath }
        if ($mode -notin @('toolbar-integration', 'notice-questions', 'settings-lifecycle', 'theme-parity', 'prompt-lease', 'native-wheel')) {
            $arguments += $output
        }
        # A self-contained publish must use its own runtime configuration, not a framework-dependent development runner's.
        & $DotNetPath exec --runtimeconfig (Join-Path $stage 'BrimDeck.runtimeconfig.json') `
            --depsfile (Join-Path $stage 'BrimDeck.deps.json') (Join-Path $stage 'BrimDeck.IslandChecks.dll') @arguments *> $log
        $code = $LASTEXITCODE
        $status = if ($code -eq 0) { 'passed' } else { 'failed' }
        $metadata = Join-Path $output 'candidate-render-metadata.json'
        if ($code -ne 0 -and (Test-Path -LiteralPath $metadata)) {
            $detail = Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json
            $errors = @($detail.errors)
            $trace = Get-Content -LiteralPath $log -Raw
            if ($errors.Count -eq 1 -and $errors[0] -eq 'Opening the search did not give the real editor input focus.' -and
                $trace.Contains('Search focus diagnostic: Activate()=False, cursorReadable=False')) {
                $status = 'blocked-desktop'
            }
        }
        $results.Add([ordered]@{ Mode=$mode; ExitCode=$code; Status=$status; Log=$log })
        Write-Output "$mode : $status (exit $code)"
    }
    [ordered]@{ Host=$hostPath; HostSha256=$hostHash; RuntimeConfiguration='published host';
        HarnessSha256=(Get-FileHash -LiteralPath (Join-Path $stage 'BrimDeck.IslandChecks.dll')).Hash;
        Capture='Actual isolated WPF root visuals; excludes compositor, physical pointer and separate popup HWNDs';
        Results=$results.ToArray() } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $evidence 'results.json') -Encoding utf8
} finally {
    Pop-Location
    $parent = [IO.Path]::GetFullPath((Join-Path $repo '.artifacts'))
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($stage)) -eq $parent -and (Test-Path -LiteralPath $stage)) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
if (@($results | Where-Object Status -eq 'failed').Count) { exit 1 }
if (@($results | Where-Object Status -eq 'blocked-desktop').Count) { exit 2 }
exit 0
