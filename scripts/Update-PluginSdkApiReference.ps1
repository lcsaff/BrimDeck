[CmdletBinding()]
param([switch]$Check)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$path=Join-Path $root 'docs/plugin-sdk/contracts-api-reference.md'
$original=[IO.File]::ReadAllText($path)
$updated=$original
foreach($name in 'PluginManifest.cs','PluginProcess.cs','PluginView.cs','PluginWire.cs','PackageArchive.cs'){
    $relative="src/BrimDeck.PluginSdk/$name"
    $source=[IO.File]::ReadAllText((Join-Path $root $relative)).TrimEnd()
    $section="## $relative"+[Environment]::NewLine+[Environment]::NewLine+"[源文件](../../$relative)"+[Environment]::NewLine+[Environment]::NewLine+'~~~csharp'+[Environment]::NewLine+$source+[Environment]::NewLine+'~~~'+[Environment]::NewLine
    $pattern='(?ms)^## '+[regex]::Escape($relative)+'\r?\n.*?(?=^## |\z)'
    if([regex]::IsMatch($updated,$pattern)){$updated=[regex]::Replace($updated,$pattern,[System.Text.RegularExpressions.MatchEvaluator]{param($match) $section+[Environment]::NewLine})}
    else{$updated=$updated.TrimEnd()+[Environment]::NewLine+[Environment]::NewLine+$section}
}
$updated=$updated.TrimEnd()+[Environment]::NewLine
if($Check){if($updated -cne $original){throw 'Public SDK API snapshot is stale.'};Write-Output 'Public SDK API snapshot is current.'}
else{[IO.File]::WriteAllText($path,$updated,[Text.UTF8Encoding]::new($false))}
