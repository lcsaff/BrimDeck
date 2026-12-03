using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;

internal static partial class Program
{
    static partial void RegisterStore(Dictionary<string, Func<Task>> groups) => groups["store"] = () => { Store(); return Task.CompletedTask; };
    private static string MakePackage(string root, string id = "example.counter", string version = "1.0.0", string content = "fixture")
    {
        var payload = Path.Combine(root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(payload);
        File.WriteAllText(Path.Combine(payload, "Counter.exe"), content);
        var manifest = PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal.Replace("example.counter", id).Replace("1.0.0", version)));
        var path = payload + ".brimplugin"; PackageArchive.Pack(manifest, payload, path); return path;
    }

    private static void Store()
    {
        using var temp = new TempDirectory();
        var directory = Path.Combine(temp.Path, "store");
        var package = MakePackage(temp.Path);
        var store = new ExternalPackageStore(directory);
        var preview = store.Preview(package);
        Check(store.Packages.Count == 0 && !Directory.Exists(Path.Combine(directory, "versions")), "preview does not install or execute");
        var first = store.Import(package, preview.Digest);
        Check(first.Manifest.Id == "example.counter" && first.Enabled, "unknown ID installs into empty profile");
        store.Import(package, preview.Digest);
        Check(new ExternalPackageStore(directory).Packages.Count == 1, "identical import is idempotent across restart");
        var changed = MakePackage(temp.Path, content: "different");
        Reject(() => store.Import(changed, store.Preview(changed).Digest), "version-content-conflict");
        Reject(() => store.Import(changed, preview.Digest), "preview-changed");
        store.SetEnabled(first.Manifest.Id, false);
        var other = MakePackage(temp.Path, "another.counter");
        store.Import(other, store.Preview(other).Digest);
        store = new ExternalPackageStore(directory);
        Check(store.Packages.Count == 2 && !store.Packages.Single(p => p.Manifest.Id == first.Manifest.Id).Enabled, "two packages coexist and disabled selection survives restart");
        var reserved = MakePackage(temp.Path, "brimdeck.counter");
        Reject(() => store.Import(reserved, store.Preview(reserved).Digest), "reserved-id");
        var collisionStore = new ExternalPackageStore(Path.Combine(temp.Path, "collision"), reservedContributions: ["example.counter.increment"]);
        Reject(() => collisionStore.Import(package, preview.Digest), "contribution-conflict");
        using (var zip = ZipFile.Open(changed, ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(zip.CreateEntry("../escape.exe").Open()); writer.Write("escape");
        }
        Reject(() => store.Import(changed, store.Preview(changed).Digest), "invalid-path");
        foreach (var alias in new[] { "CON.exe", "trailing./file", "C:escape", "dir\\file", "x/../Counter.exe", "x /file" })
            Reject(() => PackagePath.Validate(alias), "invalid-path");
        var duplicate = MakePackage(temp.Path);
        using (var zip = ZipFile.Open(duplicate, ZipArchiveMode.Update))
        { using var writer = new StreamWriter(zip.CreateEntry("counter.exe").Open()); writer.Write("duplicate"); }
        Reject(() => PackageArchive.Verify(File.ReadAllBytes(duplicate)), "duplicate-path");
        var corrupt = MakePackage(temp.Path);
        using (var zip = ZipFile.Open(corrupt, ZipArchiveMode.Update))
        { zip.GetEntry("Counter.exe")!.Delete(); using var writer = new StreamWriter(zip.CreateEntry("Counter.exe").Open()); writer.Write("corrupt"); }
        Reject(() => PackageArchive.Verify(File.ReadAllBytes(corrupt)), "digest-mismatch");
        foreach (var point in new[] { "staged", "journaled", "committed" })
        {
            string recoveryRoot = Path.Combine(temp.Path, point);
            var crash = new ExternalPackageStore(recoveryRoot, checkpoint: phase => { if (phase == point) throw new IOException("simulated termination"); });
            try { crash.Import(package, preview.Digest); } catch (IOException) { }
            var recovered = new ExternalPackageStore(recoveryRoot);
            recovered.Import(package, preview.Digest);
            Check(recovered.Packages.Count == 1 && File.Exists(Path.Combine(recovered.PackageDirectory("example.counter"), "Counter.exe")), "restart recovers " + point);
            Check(Directory.GetDirectories(Path.Combine(recoveryRoot, "staging")).Length == 0, "restart removes orphan staging directories: " + point);
        }
        string? cleared = null;
        store.Remove("example.counter", true, id => cleared = id);
        store = new ExternalPackageStore(directory);
        Check(cleared == "example.counter" && store.Packages.Single().Manifest.Id == "another.counter", "removal clears only owned data and preserves other package");
    }
}
