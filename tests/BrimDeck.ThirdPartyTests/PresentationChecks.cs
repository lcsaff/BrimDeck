using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.PluginSdk;
using BrimDeck.PluginHost;

internal static partial class Program
{
    static partial void RegisterPresentation(Dictionary<string, Func<Task>> groups) => groups["presentation"] = Presentation;

    private static async Task Presentation()
    {
        var legacy = PluginManifest.Parse(System.Text.Encoding.UTF8.GetBytes(Minimal));
        Check(!JsonSerializer.SerializeToNode(legacy, PluginJson.Options)!["contributions"]![0]!.AsObject().ContainsKey("layout"), "old manifest retains absent layout");
        var document = JsonNode.Parse(Minimal)!.AsObject();
        document["requiredFeatures"] = new JsonArray("declarative-ui-v2");
        document["contributions"] = JsonNode.Parse("""
            [{"id":"example.counter.page","kind":"page","title":"Editor","layout":"split-editor","controls":[
              {"id":"tools","kind":"row","variant":"toolbar","children":[
                {"id":"mark","kind":"group","variant":"icon-badge","icon":"languages","children":[{"id":"connection","kind":"status","variant":"dot","label":"Connection"}]},
                {"id":"actions","kind":"row","variant":"trailing","alignment":"end","children":[{"id":"copy","kind":"button","variant":"icon","icon":"copy","label":"Copy","labelMode":"accessible"}]}]},
              {"id":"editors","kind":"columns","children":[
                {"id":"source","kind":"input","variant":"editor","label":"Source","labelMode":"accessible","placeholder":"Enter text","description":"Editable text","multiline":true},
                {"id":"target","kind":"output","variant":"editor","label":"Result","labelMode":"accessible","multiline":true}]}]}]
            """);
        PluginManifest Read(JsonObject value) => PluginManifest.Parse(JsonSerializer.SerializeToUtf8Bytes(value, PluginJson.Options));
        var parsed = Read(document);
        var serialized = JsonSerializer.SerializeToNode(parsed, PluginJson.Options)!;
        Check(JsonNode.DeepEquals(document["contributions"], serialized["contributions"]?.DeepClone() is { } contributions ? StripDefaults(contributions) : null), "H1 presentation fields survive manifest round trip");
        Check(parsed.Protocol == new ProtocolRange(1, 1), "presentation feature keeps wire protocol 1");
        var control = document["contributions"]![0]!["controls"]![0]!.AsObject();
        void Invalid(Action<JsonObject> change, string code = "invalid-manifest")
        {
            var copy = (JsonObject)document.DeepClone(); change(copy); Reject(() => Read(copy), code);
        }
        Invalid(d => d["requiredFeatures"] = new JsonArray("future"), "unsupported-feature");
        Invalid(d => d.Remove("requiredFeatures"));
        Invalid(d => d["contributions"]![0]!["layout"] = "arbitrary");
        void BadControl(Action<JsonObject> change) => Invalid(d => change(d["contributions"]![0]!["controls"]![0]!.AsObject()));
        BadControl(c => c["icon"] = "unknown");
        BadControl(c => c["icon"] = "copy");
        BadControl(c => c["variant"] = "unknown");
        BadControl(c => c["variant"] = "dot");
        BadControl(c => c["alignment"] = "center");
        BadControl(c => c["labelMode"] = "hidden");
        BadControl(c => c["children"]![0]!["icon"] = null);
        BadControl(c => c["children"]![0]!["children"]![0]!["variant"] = "icon");
        BadControl(c => c["children"]![1]!["id"] = "mark");
        BadControl(c => { var nested = c; for (int i = 0; i < 10; i++) { var next = new JsonObject { ["id"] = "level-" + i, ["kind"] = "row" }; nested["children"] = new JsonArray(next); nested = next; } });
        BadControl(c => c["children"] = new JsonArray(Enumerable.Range(0, PluginLimits.Controls).Select(i => (JsonNode)new JsonObject { ["id"] = "node-" + i, ["kind"] = "status" }).ToArray()));
        foreach (string icon in new[] { "languages", "arrow-right-left", "copy", "scan-text", "settings-2", "eye", "eye-off", "radar", "plug-zap", "shield-check" })
        {
            var copy = (JsonObject)document.DeepClone(); copy["contributions"]![0]!["controls"]![0]!["children"]![1]!["children"]![0]!["icon"] = icon;
            Read(copy); Check(true, "allowed logical icon: " + icon);
        }
        await PresentationState();
    }

    private static async Task PresentationState()
    {
        var services = new RecordingServices();
        var manifest = WorkerManifest();
        manifest = manifest with { Contributions = [.. manifest.Contributions, new() { Id = "fixture.worker.settings", Kind = "settings", Title = "Settings" }] };
        await using var runtime = new PluginRuntime(new Version(1, 0), new MemorySettings());
        await runtime.LoadAsync([ExternalPluginSession.Definition(manifest, WorkerDirectory, services)]);
        var session = runtime.GetPackageProvider<ExternalPluginSession>(manifest.Id)!;
        var states = new List<PluginMessage>();
        session.StateReceived += state => { lock (states) states.Add(state); };
        var first = await session.PageMessageAsync(new("fixture.worker.page", "presentation-a", "snapshot", "presentation", Generation: 3));
        Check(first.Payload?["output"]?.GetValue<string>() == "first+second", "snapshot includes ordered append state");
        Check(first.Payload?["$tones"]?["output"]?.GetValue<string>() == "muted" && first.Payload?["$visible"]?["output"]?.GetValue<bool>() == false &&
            first.Payload?["$enabled"]?["output"]?.GetValue<bool>() == false, "snapshot retains tone, visible and enabled together");
        var other = await session.PageMessageAsync(new("fixture.worker.page", "presentation-b", "snapshot"));
        Check(other.Payload?["$tones"]?["output"] is null && other.Payload?["$visible"]?["output"] is null, "presentation state is isolated by page instance");
        var refreshed = await session.PageMessageAsync(new("fixture.worker.page", "presentation-a", "snapshot", "stale-presentation", Generation: 3));
        Check(refreshed.Payload?["output"]?.GetValue<string>() == "first+second" && refreshed.Payload?["$tones"]?["output"]?.GetValue<string>() == "muted" &&
            refreshed.Sequence == first.Sequence, "old generation cannot overwrite values or presentation or advance sequence");
        lock (states)
        {
            var updates = states.Where(s => s.PageInstanceId == "presentation-a").ToArray();
            Check(updates.Length == 2 && updates[0].Sequence + 1 == updates[1].Sequence && updates[1].Sequence == first.Sequence &&
                updates[1].Payload?[0]?["tone"]?.GetValue<string>() == "muted", "incremental presentation matches snapshot sequence and values");
        }
        var settings = await runtime.ExecuteAsync("fixture.worker.run", new JsonObject { ["mode"] = "settings", ["target"] = "fixture.worker.settings" });
        Check(settings.Success && services.Type == "show-settings" && services.Payload?["id"]?.GetValue<string>() == "fixture.worker.settings", "SDK requests owned settings through dedicated service");
        foreach (string target in new[] { "fixture.other.settings", "fixture.worker.page", "fixture.worker.run" })
        {
            services.Type = null;
            var rejected = await runtime.ExecuteAsync("fixture.worker.run", new JsonObject { ["mode"] = "settings", ["target"] = target });
            Check(!rejected.Success && services.Type is null, "settings navigation rejects foreign or wrong-kind contribution: " + target);
        }
    }

    private static JsonNode StripDefaults(JsonNode node)
    {
        if (node is JsonObject obj)
            foreach (var (key, value) in obj.ToArray())
                if (value is JsonValue scalar && scalar.TryGetValue<bool>(out var boolean) && !boolean) obj.Remove(key);
                else if (value is not null) StripDefaults(value);
        if (node is JsonArray array) foreach (var child in array.OfType<JsonNode>()) StripDefaults(child);
        return node;
    }

    private static async Task LegacySdkCompatibility(string archive)
    {
        var verified = PackageArchive.Verify(File.ReadAllBytes(archive));
        using var temp = new TempDirectory();
        System.IO.Compression.ZipFile.ExtractToDirectory(archive, temp.Path);
        var sdk = System.IO.Path.Combine(temp.Path, "BrimDeck.PluginSdk.dll");
        Check(System.Diagnostics.FileVersionInfo.GetVersionInfo(sdk).ProductVersion?.StartsWith("1.0.0", StringComparison.Ordinal) == true,
            "compatibility input contains actual SDK 1.0.0 binary");
        var isolated = new System.Runtime.Loader.AssemblyLoadContext("legacy-sdk-check", isCollectible: true);
        try
        {
            using var binary = new MemoryStream(File.ReadAllBytes(sdk));
            var type = isolated.LoadFromStream(binary).GetType("BrimDeck.PluginSdk.PluginManifest")!;
            var json = JsonNode.Parse(Minimal)!.AsObject(); json["requiredFeatures"] = new JsonArray("declarative-ui-v2");
            var oldManifest = JsonSerializer.Deserialize(json.ToJsonString(), type, PluginJson.Options)!;
            try { type.GetMethod("Validate")!.Invoke(oldManifest, null); throw new Exception("FAIL old SDK accepted unsupported feature"); }
            catch (System.Reflection.TargetInvocationException error)
            { Check(error.InnerException?.GetType().GetProperty("Code")?.GetValue(error.InnerException)?.ToString() == "unsupported-feature", "actual SDK 1.0.0 refuses new feature"); }
        }
        finally { isolated.Unload(); }
        await using var runtime = new PluginRuntime(new Version(1, 0), new MemorySettings());
        await runtime.LoadAsync([ExternalPluginSession.Definition(verified.Manifest, temp.Path)]);
        string command = verified.Manifest.Contributions.First(c => c.Kind == "command").Id;
        var result = await runtime.ExecuteAsync(command);
        Check(result.Success, "actual SDK 1.0.0 plugin executes on updated host protocol");
        var session = runtime.GetPackageProvider<ExternalPluginSession>(verified.Manifest.Id)!;
        string page = verified.Manifest.Contributions.First(c => c.Kind == "page").Id;
        var snapshot = await session.PageMessageAsync(new(page, "legacy-binary-page", "snapshot"));
        Check(snapshot.Payload is JsonObject && snapshot.Sequence > 0, "actual old binary returns page snapshot and sequence");
    }
}
