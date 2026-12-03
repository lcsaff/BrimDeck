# Builds the portable zip from a dotnet publish folder. Dot-source this file, then call New-PortablePackage.
# The zip holds one folder with the published files and BrimDeck.portable, which lists every file of the package
# (relative paths, one per line). The app treats a folder with that list as a portable copy and replaces only the listed
# files when it updates itself (PortableUpdate in BrimDeck.Core). The installer is built from the same folder without it.
function New-PortablePackage {
    param(
        [Parameter(Mandatory)][string]$SourceDir,
        [Parameter(Mandatory)][string]$Destination,
        [string]$Folder = 'BrimDeck',
        [switch]$CoreOnly
    )
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $listName = 'BrimDeck.portable'
    $root = [IO.Path]::GetFullPath($SourceDir).TrimEnd('\') + '\'
    $files = @(Get-ChildItem -LiteralPath $root -Recurse -File | ForEach-Object { $_.FullName.Substring($root.Length) } |
        Where-Object { $_ -ne $listName -and (!$CoreOnly -or !$_.StartsWith('plugins\', [StringComparison]::OrdinalIgnoreCase)) } | Sort-Object)
    # The full portable edition keeps both historical command paths for third-party scripts.
    $commands = [ordered]@{
        'brim.exe' = 'plugins/brimdeck.agent/helpers/brim.exe'
        'BrimDeck.Notify.exe' = 'plugins/brimdeck.notices/helpers/BrimDeck.Notify.exe'
    }
    $files = @($files | Where-Object { !$commands.Contains($_) })
    if (Test-Path -LiteralPath $Destination) { Remove-Item -LiteralPath $Destination }
    $zip = [IO.Compression.ZipFile]::Open($Destination, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $root $file), "$Folder/$($file.Replace('\', '/'))",
                [IO.Compression.CompressionLevel]::Optimal)
        }
        if (!$CoreOnly) {
            $aliases = @()
            foreach ($name in $commands.Keys) {
                $source = Join-Path $root $commands[$name]
                if ([IO.File]::Exists($source)) {
                    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, "$Folder/$name", [IO.Compression.CompressionLevel]::Optimal)
                    $files += $name
                    $aliases += $name
                }
            }
            $fullOnly = 'BrimDeck.full-only'
            $inventory = [IO.StreamWriter]::new($zip.CreateEntry("$Folder/$fullOnly").Open(), [Text.UTF8Encoding]::new($false))
            try { foreach ($name in $aliases) { $inventory.WriteLine($name) } }
            finally { $inventory.Dispose() }
            $files += $fullOnly
        }
        if ($CoreOnly) {
            [void]$zip.CreateEntry("$Folder/BrimDeck.core")
            $files += 'BrimDeck.core'
        }
        $writer = [IO.StreamWriter]::new($zip.CreateEntry("$Folder/$listName").Open(), [Text.UTF8Encoding]::new($false))
        try { foreach ($file in $files + $listName) { $writer.WriteLine($file) } }
        finally { $writer.Dispose() }
    }
    finally { $zip.Dispose() }
    Get-Item -LiteralPath $Destination
}
