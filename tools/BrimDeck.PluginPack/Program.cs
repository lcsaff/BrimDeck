using BrimDeck.PluginSdk;
try
{
    if (args is not ["pack", "--manifest", var manifest, "--payload", var payload, "--out", var output])
        throw new ArgumentException("Usage: brimpack pack --manifest <file> --payload <publish-dir> --out <file>");
    PackageArchive.Pack(PluginManifest.Parse(File.ReadAllBytes(manifest)), payload, output);
    var package = PackageArchive.Verify(File.ReadAllBytes(output));
    Console.WriteLine($"{package.Manifest.Id} {package.Manifest.Version} {package.Digest} {Path.GetFullPath(output)}");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"{(error as PluginException)?.Code ?? "pack-failed"}: {error.Message}");
    return 1;
}
