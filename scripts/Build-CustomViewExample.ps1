[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($SdkDirectory)
$output=[IO.Path]::GetFullPath($OutputDirectory)
if((Test-Path -LiteralPath $output) -and @(Get-ChildItem -LiteralPath $output -Force).Count){throw 'Example output must be a new empty directory.'}
[void][IO.Directory]::CreateDirectory($output)
$author=[IO.Directory]::CreateTempSubdirectory('brimdeck-custom-view-author-').FullName
if(!(Test-Path -LiteralPath "$sdk/custom-template/Studio.csproj")){throw 'The SDK attachment must include its public custom-template.'}
Copy-Item -Path "$sdk/custom-template/*" -Destination $author -Recurse
$feed=[Security.SecurityElement]::Escape((Join-Path $sdk 'nuget'))
"<configuration><packageSources><clear/><add key='sdk' value='$feed'/><add key='nuget' value='https://api.nuget.org/v3/index.json'/></packageSources></configuration>" | Set-Content "$author/NuGet.Config"
dotnet restore "$author/Studio.csproj" -r win-x64 --configfile "$author/NuGet.Config" --packages "$author/packages"
if($LASTEXITCODE -ne 0){throw 'Independent custom author restore failed.'}
$payload=Join-Path $output 'payload-v1'
dotnet publish "$author/Studio.csproj" -c Release -r win-x64 --self-contained true --no-restore "-p:RestorePackagesPath=$author/packages" -o $payload
if($LASTEXITCODE -ne 0){throw 'Independent custom author publish failed.'}
$packer=Join-Path $sdk 'brimpack/brimpack.exe'
& $packer pack --manifest "$author/plugin.json" --payload $payload --out "$output/studio-v1.brimplugin"
if($LASTEXITCODE -ne 0){throw 'Custom v1 pack failed.'}
Copy-Item -LiteralPath $payload -Destination "$output/payload-v2" -Recurse
$html=Get-Content "$output/payload-v2/ui/index.html" -Raw
$html.Replace('data-layout="v1"','data-layout="v2"').Replace('id="revision">v1','id="revision">v2') | Set-Content "$output/payload-v2/ui/index.html"
Add-Content "$output/payload-v2/ui/studio.css" '.tile{background:#9464c4;animation-duration:.6s}main{grid-template-columns:1fr 1.6fr}.chart{order:2}'
$manifest=Get-Content "$author/plugin.json" -Raw | ConvertFrom-Json
$manifest.version='2.0.0'
$manifest | ConvertTo-Json -Depth 16 | Set-Content "$output/plugin-v2.json"
& $packer pack --manifest "$output/plugin-v2.json" --payload "$output/payload-v2" --out "$output/studio-v2.brimplugin"
if($LASTEXITCODE -ne 0){throw 'Custom v2 pack failed.'}
((Get-Content "$author/plugin.json" -Raw).Replace('example.studio','sample.canvas')) | Set-Content "$output/plugin-other.json"
& $packer pack --manifest "$output/plugin-other.json" --payload $payload --out "$output/studio-other.brimplugin"
if($LASTEXITCODE -ne 0){throw 'Second custom plugin pack failed.'}
$v1=(Get-FileHash "$payload/Studio.dll").Hash.ToLowerInvariant()
$v2=(Get-FileHash "$output/payload-v2/Studio.dll").Hash.ToLowerInvariant()
if($v1 -ne $v2){throw 'The UI-only update changed business binaries.'}
[ordered]@{sdkVersion='1.2.0';authorSource=$author;references=@('BrimDeck.PluginSdk');businessBinarySha256=$v1;businessBinaryUnchanged=$true;changes=@('plugin.json package version','ui/index.html','ui/studio.css')} | ConvertTo-Json -Depth 5 | Set-Content "$output/author-build.json"
Copy-Item -LiteralPath "$author/Program.cs","$author/Studio.csproj","$author/plugin.json" -Destination $output
Write-Output "Independent custom view examples: $output"
