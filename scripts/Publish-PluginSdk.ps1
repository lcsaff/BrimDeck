[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $output) -and @(Get-ChildItem -LiteralPath $output -Force).Count) { throw 'SDK output must be a new empty directory.' }
[void][IO.Directory]::CreateDirectory($output)
$sdk = Join-Path $output 'sdk'
[void][IO.Directory]::CreateDirectory($sdk)
Push-Location $root
try {
    $version = ([xml](Get-Content src/BrimDeck.PluginSdk/BrimDeck.PluginSdk.csproj -Raw)).Project.PropertyGroup.Version
    dotnet pack src/BrimDeck.PluginSdk -c Release -o "$sdk/nuget"
    if ($LASTEXITCODE -ne 0) { throw 'SDK NuGet packaging failed.' }
    dotnet publish tools/BrimDeck.PluginPack -c Release -r win-x64 --self-contained true -o "$sdk/brimpack"
    if ($LASTEXITCODE -ne 0) { throw 'Packer publish failed.' }
    [void][IO.Directory]::CreateDirectory("$sdk/lib")
    Copy-Item -LiteralPath 'src/BrimDeck.PluginSdk/bin/Release/net10.0/BrimDeck.PluginSdk.dll' -Destination "$sdk/lib"
    Copy-Item -LiteralPath 'templates/third-party-plugin' -Destination "$sdk/template" -Recurse
    Copy-Item -LiteralPath 'docs/plugin-sdk/v1.md' -Destination "$sdk/README.md"
    dotnet publish tests/ThirdPartyAcceptance/BrimDeck.AcceptanceDriver -c Release -r win-x64 --self-contained true -o "$output/driver"
    if ($LASTEXITCODE -ne 0) { throw 'Independent desktop driver publish failed.' }
    Copy-Item -LiteralPath 'tests/ThirdPartyAcceptance/Test-InstalledHost.ps1' -Destination $output
    $author = [IO.Directory]::CreateTempSubdirectory('brimdeck-sdk-offline-author-').FullName
    Copy-Item -Path "$sdk/template/*" -Destination $author -Recurse -Force
    $sdkSource = [Security.SecurityElement]::Escape("$sdk/nuget")
    "<configuration><packageSources><clear/><add key='sdk' value='$sdkSource'/><add key='nuget' value='https://api.nuget.org/v3/index.json'/></packageSources></configuration>" | Set-Content "$author/NuGet.Config" -Encoding utf8
    dotnet restore "$author/Counter.csproj" -r win-x64 --configfile "$author/NuGet.Config" --packages "$author/packages"
    if ($LASTEXITCODE -ne 0) { throw 'Independent template restore failed.' }
    dotnet publish "$author/Counter.csproj" -c Release -r win-x64 --self-contained true --no-restore "-p:RestorePackagesPath=$author/packages" -o "$author/payload"
    if ($LASTEXITCODE -ne 0) { throw 'Independent template publish failed.' }
    [void][IO.Directory]::CreateDirectory("$sdk/compatibility")
    & "$sdk/brimpack/brimpack.exe" pack --manifest "$author/plugin.json" --payload "$author/payload" --out "$sdk/compatibility/counter-1.0.0.brimplugin"
    if ($LASTEXITCODE -ne 0) { throw 'Independent template packing failed.' }
    $metadata = [ordered]@{ sdkVersion = "$version"; protocol = 1; commit = (git rev-parse HEAD); dirty = [bool](git status --porcelain --untracked-files=no); os = [Environment]::OSVersion.VersionString; dependencies = @('BrimDeck.PluginSdk') }
    $metadata | ConvertTo-Json -Depth 4 | Set-Content "$sdk/sdk.json" -Encoding utf8
    [IO.Compression.ZipFile]::CreateFromDirectory($sdk, "$output/BrimDeck-PluginSdk-$version-win-x64.zip")
    $acceptance = [IO.Directory]::CreateTempSubdirectory('brimdeck-acceptance-attachment-').FullName
    Copy-Item -LiteralPath "$output/driver" -Destination "$acceptance/driver" -Recurse
    Copy-Item -LiteralPath "$output/Test-InstalledHost.ps1", 'tests/ThirdPartyAcceptance/README.md' -Destination $acceptance
    [IO.Compression.ZipFile]::CreateFromDirectory($acceptance, "$output/BrimDeck-AcceptanceDriver-$version-win-x64.zip")
    Get-ChildItem -LiteralPath $output -File | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
    } | Set-Content "$output/SHA256SUMS.txt" -Encoding utf8
    Write-Output "SDK artifacts: $output"
} finally { Pop-Location }
