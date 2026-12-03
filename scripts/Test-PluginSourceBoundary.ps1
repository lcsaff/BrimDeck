[CmdletBinding()]
param(
    [string]$DotNetPath = 'dotnet',
    [string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$hostDirectory = [IO.Path]::GetFullPath((Join-Path $repository 'src/BrimDeck')) + [IO.Path]::DirectorySeparatorChar
$hostProject = Join-Path $hostDirectory 'BrimDeck.csproj'
# These two interface-related migrations wait for the settings work to finish.
$deferred = @('AgendaFields.cs', 'InkCentredText.cs')
$projects = @(& git -C $repository ls-files --cached --others --exclude-standard -- 'plugins/*.csproj')
if ($LASTEXITCODE -ne 0 -or $projects.Count -eq 0) { throw 'Cannot enumerate plugin projects.' }
$violations = [Collections.Generic.List[string]]::new()
$deferredCount = 0
foreach ($relative in $projects) {
    $project = Join-Path $repository $relative
    $output = @(& $DotNetPath msbuild $project -nologo "-p:Configuration=$Configuration" -getItem:Compile,ProjectReference)
    if ($LASTEXITCODE -ne 0) { throw "Cannot evaluate $relative." }
    $items = ($output -join [Environment]::NewLine | ConvertFrom-Json).Items
    foreach ($item in $items.Compile) {
        $path = [IO.Path]::GetFullPath($item.FullPath)
        if (!$path.StartsWith($hostDirectory, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $source = $path.Substring($hostDirectory.Length)
        if ($relative -eq 'plugins/brimdeck.agenda/BrimDeck.Agenda.csproj' -and $source -in $deferred) {
            $deferredCount++
        } else { $violations.Add("$relative compiles host source $source") }
    }
    foreach ($item in $items.ProjectReference) {
        if ([IO.Path]::GetFullPath($item.FullPath) -eq $hostProject) {
            $violations.Add("$relative references the desktop host project")
        }
    }
}
if ($violations.Count) { throw ($violations -join [Environment]::NewLine) }
Write-Output "PASS $($projects.Count) plugin projects evaluated; $deferredCount deferred interface source references."
