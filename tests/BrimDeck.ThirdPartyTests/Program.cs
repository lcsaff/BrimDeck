using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BrimDeck.PluginSdk;

internal static partial class Program
{
    private static int _checks;
    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["legacy-sdk", var legacyPackage])
            { await LegacySdkCompatibility(legacyPackage); Console.WriteLine($"PASS legacy-sdk: {_checks} checks"); return 0; }
            var group = args.SingleOrDefault() ?? "all";
            var groups = new Dictionary<string, Func<Task>> { ["sdk"] = Sdk };
            RegisterStore(groups); RegisterRuntime(groups); RegisterUpdate(groups); RegisterPresentation(groups); RegisterCustomView(groups);
            if (group == "all") { foreach (var run in groups.Values) await run(); }
            else if (groups.TryGetValue(group, out var run)) await run();
            else throw new ArgumentException("Unknown test group: " + group);
            Console.WriteLine($"PASS {group}: {_checks} checks");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    static partial void RegisterStore(Dictionary<string, Func<Task>> groups);
    static partial void RegisterRuntime(Dictionary<string, Func<Task>> groups);
    static partial void RegisterUpdate(Dictionary<string, Func<Task>> groups);
    static partial void RegisterPresentation(Dictionary<string, Func<Task>> groups);
    static partial void RegisterCustomView(Dictionary<string, Func<Task>> groups);

    private const string Minimal = """
        {"id":"example.counter","version":"1.0.0","name":"Counter","author":"Example",
         "protocol":{"min":1,"max":1},"entry":"Counter.exe",
         "contributions":[{"kind":"command","id":"example.counter.increment","title":"Increment"}]}
        """;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAIL " + message);
        _checks++; Console.WriteLine("PASS " + message);
    }
    private static void Reject(Action action, string code)
    {
        try { action(); } catch (PluginException error) { Check(error.Code == code, $"reject {code}, actual {error.Code}"); return; }
        throw new Exception("FAIL expected " + code);
    }

    private static async Task Sdk()
    {
        var manifest = PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal));
        var roundTrip = PluginManifest.Parse(JsonSerializer.SerializeToUtf8Bytes(manifest, PluginJson.Options));
        Check(roundTrip.Id == "example.counter" && roundTrip.Contributions.Single().Kind == "command", "minimal manifest round trip");
        Check(PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal.Replace("\"author\"", "\"futureOptional\":true,\"author\""))).Name == "Counter", "optional fields are ignored");
        var pageJson = Minimal.Replace("\"kind\":\"command\"", "\"kind\":\"page\"");
        var iconJson = pageJson.Replace("\"title\":", "\"navigationIcon\":\"languages\",\"title\":");
        PluginManifest Read(string json) => PluginManifest.Parse(Encoding.UTF8.GetBytes(json));
        var iconManifest = Read(iconJson);
        Check(JsonSerializer.Serialize(iconManifest, PluginJson.Options).Contains("\"navigationIcon\":\"languages\""),
            "page navigation icon survives manifest serialization");
        Check(!JsonSerializer.Serialize(Read(pageJson), PluginJson.Options).Contains("navigationIcon"),
            "omitting the page icon preserves the original manifest");
        Reject(() => Read(iconJson.Replace("languages", "unsupported")), "invalid-manifest");
        Reject(() => Read(iconJson.Replace("\"kind\":\"page\"", "\"kind\":\"settings\"")), "invalid-manifest");
        Reject(() => PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal.Replace("\"min\":1", "\"min\":2"))), "incompatible-protocol");
        Reject(() => PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal.Replace("Counter.exe", "../Counter.exe"))), "invalid-path");
        Reject(() => PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal.Replace("\"entry\":\"Counter.exe\",", ""))), "invalid-manifest");
        Reject(() => PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal.Replace("\"contributions\":[", "\"contributions\":[{\"kind\":\"command\",\"id\":\"example.counter.increment\",\"title\":\"Again\"},"))), "duplicate-id");
        Reject(() => PluginManifest.Parse(Encoding.UTF8.GetBytes(Minimal.Replace("\"protocol\":", "\"requiredFeatures\":[\"future\"],\"protocol\":"))), "unsupported-feature");
        using var temp = new TempDirectory();
        var payload = Path.Combine(temp.Path, "payload"); Directory.CreateDirectory(payload);
        File.WriteAllText(Path.Combine(payload, "Counter.exe"), "fixture-payload");
        var archive = Path.Combine(temp.Path, "counter.brimplugin");
        PackageArchive.Pack(manifest, payload, archive);
        var verified = PackageArchive.Verify(File.ReadAllBytes(archive));
        Check(verified.Manifest.Files.Single().Value.Sha256 == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("fixture-payload"))), "package records actual SHA256");
        using (var zip = ZipFile.OpenRead(archive)) Check(zip.GetEntry("Counter.exe") != null && zip.GetEntry("plugin.json") != null, "archive contains entry and manifest");
        var iconArchive = Path.Combine(temp.Path, "icon.brimplugin");
        PackageArchive.Pack(iconManifest, payload, iconArchive);
        var storePath = Path.Combine(temp.Path, "store");
        var store = new BrimDeck.PluginHost.ExternalPackageStore(storePath);
        store.Import(iconArchive, store.Preview(iconArchive).Digest);
        var indexPath = Path.Combine(storePath, "index.json");
        RemoveNavigationIconFromIndex(indexPath, iconManifest.Id, 0);
        store = new BrimDeck.PluginHost.ExternalPackageStore(storePath);
        store.PackageDirectory(iconManifest.Id, out var installedManifest);
        Check(JsonSerializer.Serialize(installedManifest, PluginJson.Options).Contains("\"navigationIcon\":\"languages\""),
            "host upgrade reads the icon from a package installed by an older host");
        File.WriteAllText(Path.Combine(payload, "config.json"), "private");
        Reject(() => PackageArchive.Pack(manifest, payload, archive), "private-file");
        File.Delete(Path.Combine(payload, "config.json"));
        File.Delete(Path.Combine(payload, "Counter.exe"));
        Reject(() => PackageArchive.Pack(manifest, payload, archive), "missing-entry");
        using var stream = new MemoryStream();
        var message = new PluginMessage { Type = "command", RequestId = "1", ActivationId = "a", Payload = JsonSerializer.SerializeToNode(new { id = "example.counter.increment" }) };
        await PluginWire.WriteAsync(stream, message);
        stream.Position = 0;
        var received = await PluginWire.ReadAsync(stream);
        Check(received?.RequestId == "1" && received.Type == "command", "framed wire round trip");
        using var oversized = new MemoryStream(BitConverter.GetBytes(PluginLimits.MessageBytes + 1));
        try { await PluginWire.ReadAsync(oversized); throw new Exception("oversize frame accepted"); }
        catch (PluginException error) { Check(error.Code == "message-too-large", "oversize frame rejected before allocation"); }
    }

    private static void RemoveNavigationIconFromIndex(string path, string pluginId, int contributionIndex)
    {
        var index = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var contribution = index[pluginId]!["manifest"]!["contributions"]![contributionIndex]!.AsObject();
        if (!contribution.Remove("navigationIcon")) throw new InvalidOperationException("Expected an icon in the modern index.");
        File.WriteAllText(path, index.ToJsonString());
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("brimdeck-third-party-").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
}
