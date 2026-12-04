using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.PluginSdk;
using BrimDeck.PluginHost;

internal static partial class Program
{
    static partial void RegisterCustomView(Dictionary<string, Func<Task>> groups) => groups["custom-view"] = CustomView;
    private static async Task CustomView()
    {
        var json = JsonNode.Parse(Minimal)!.AsObject();
        json["requiredFeatures"] = new JsonArray("custom-webview-v1");
        json["contributions"] = JsonNode.Parse("""[{"id":"example.counter.page","kind":"page","title":"Studio","view":{"type":"web","entry":"ui/index.html","bridgeVersion":1}}]""");
        PluginManifest Read(JsonObject value) => PluginManifest.Parse(JsonSerializer.SerializeToUtf8Bytes(value, PluginJson.Options));
        var manifest = Read(json);
        Check(JsonSerializer.SerializeToNode(manifest, PluginJson.Options)?["contributions"]?[0]?["view"]?["entry"]?.GetValue<string>() == "ui/index.html", "web descriptor round trip");
        void Invalid(Action<JsonObject> change, string code="invalid-manifest") { var copy=(JsonObject)json.DeepClone(); change(copy); Reject(()=>Read(copy),code); }
        Invalid(d=>d.Remove("requiredFeatures"));
        Invalid(d=>d["contributions"]![0]!["view"]!["type"]="wpf");
        Invalid(d=>d["contributions"]![0]!["view"]!["bridgeVersion"]=2);
        Invalid(d=>d["contributions"]![0]!["view"]!["preferredWidth"]=100000);
        Invalid(d=>d["contributions"]![0]!["view"]!["preferredHeight"]=1);
        Invalid(d=>d["contributions"]![0]!["view"]!["entry"]="../outside.html","invalid-path");
        Invalid(d=>d["contributions"]![0]!["layout"]="flow");
        Invalid(d=>d["contributions"]![0]!["controls"]=JsonNode.Parse("""[{"id":"state","kind":"status"}]"""));
        Invalid(d=>d["contributions"]![0]!["kind"]="command");
        using var temp = new TempDirectory(); var payload=Path.Combine(temp.Path,"payload");Directory.CreateDirectory(payload);
        File.WriteAllText(Path.Combine(payload,"Counter.exe"),"fixture");
        var archive=Path.Combine(temp.Path,"custom.brimplugin");
        Reject(()=>PackageArchive.Pack(manifest,payload,archive),"missing-view-entry");
        Directory.CreateDirectory(Path.Combine(payload,"ui"));File.WriteAllText(Path.Combine(payload,"ui/index.html"),"<h1>Studio</h1>");
        PackageArchive.Pack(manifest,payload,archive);var verified=PackageArchive.Verify(File.ReadAllBytes(archive));
        Check(verified.Manifest.Files.ContainsKey("ui/index.html"),"custom entry belongs to authenticated package inventory");
        File.WriteAllText(Path.Combine(payload,"ui/config.json"),"private");Reject(()=>PackageArchive.Pack(manifest,payload,archive),"private-file");
        await CustomViewRuntime();
    }
    private static async Task CustomViewRuntime()
    {
        var method=typeof(ExternalPluginSession).GetMethod("ViewMessageAsync") ?? throw new Exception("FAIL missing instance-bound custom view routing");
        var manifest=WorkerManifest() with { RequiredFeatures=["custom-webview-v1"], Contributions=[
            new(){Id="fixture.worker.page",Kind="page",Title="Web",View=new(){Type="web",Entry="ui.html"}},
            new(){Id="fixture.worker.settings",Kind="settings",Title="Web settings",View=new(){Type="web",Entry="ui.html"}}] };
        await using var runtime=new PluginRuntime(new Version(1,0),new MemorySettings());
        await runtime.LoadAsync([ExternalPluginSession.Definition(manifest,WorkerDirectory)]);
        var session=runtime.GetPackageProvider<ExternalPluginSession>(manifest.Id)!;
        Task<PluginMessage> Send(PluginViewEvent view) => (Task<PluginMessage>)method.Invoke(session,[view,CancellationToken.None])!;
        var first=await Send(new("fixture.worker.page","web-a","snapshot"));
        var next=await Send(new("fixture.worker.page","web-a","increment",Generation:1));
        Check(first.Payload?["count"]?.GetValue<int>()==0&&next.Payload?["count"]?.GetValue<int>()==1&&next.Sequence>first.Sequence,"custom state snapshot and increment share ordered sequence");
        var other=await Send(new("fixture.worker.page","web-b","snapshot"));
        Check(other.Payload?["count"]?.GetValue<int>()==0,"custom state has per-instance isolation");
        var stale=await Send(new("fixture.worker.page","web-a","stale",Generation:1));
        Check(stale.Sequence==next.Sequence&&stale.Payload?["count"]?.GetValue<int>()==1,"old generation cannot mutate custom snapshot or sequence");
        async Task Rejected(PluginViewEvent view,string code)
        { try{await Send(view);}catch(PluginException error){Check(error.Code==code,"custom request rejects "+code);return;}catch(System.Reflection.TargetInvocationException error)when(error.InnerException is PluginException fault){Check(fault.Code==code,"custom request rejects "+code);return;}throw new Exception("FAIL custom view request accepted"); }
        await Rejected(new("fixture.worker.settings","web-a","snapshot"),"invalid-message");
        await Rejected(new("fixture.other.page","web-c","snapshot"),"invalid-message");
        await Rejected(new("fixture.worker.page","web-a","bad\nevent",Generation:1),"invalid-message");
        await Rejected(new("fixture.worker.page","web-a","oversize",Generation:2),"message-too-large");
        Check((await Send(new("fixture.worker.page","web-a","snapshot",Generation:2))).Payload?["count"]?.GetValue<int>()==1,"oversize state rejection preserves prior recoverable snapshot");
        await session.ReleaseViewAsync("web-a");
        var reopened=await Send(new("fixture.worker.page","web-a","snapshot"));
        Check(reopened.Payload?["count"]?.GetValue<int>()==0&&reopened.Sequence==1,"final view closure retires SDK snapshot and plugin instance state");
        using var raceDirectory=new TempDirectory();string gate=Path.Combine(raceDirectory.Path,"view-race");
        var inFlight=Send(new("fixture.worker.page","web-a","delayed",new JsonObject{["gate"]=gate},1));
        while(!File.Exists(gate+".started"))await Task.Delay(10);
        var closing=session.ReleaseViewAsync("web-a");await Task.Delay(100);File.WriteAllText(gate+".release","");
        await Task.WhenAll(inFlight,closing);
        Check((await Send(new("fixture.worker.page","web-a","snapshot"))).Payload?["count"]?.GetValue<int>()==0,"closing an in-flight event retires SDK and business state after the event finishes");
        string delayed=Path.Combine(raceDirectory.Path,"delayed");Directory.CreateDirectory(delayed);
        foreach(string file in Directory.GetFiles(WorkerDirectory))File.Copy(file,Path.Combine(delayed,Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(delayed,"fixture-mode.txt"),"delay");
        await using var startingRuntime=new PluginRuntime(new Version(1,0),new MemorySettings());
        await startingRuntime.LoadAsync([ExternalPluginSession.Definition(manifest,delayed)]);
        var starting=startingRuntime.GetPackageProvider<ExternalPluginSession>(manifest.Id)!;
        var startingView=starting.ViewMessageAsync(new("fixture.worker.page","startup-close","snapshot"));
        await Task.Delay(100);await starting.ReleaseViewAsync("startup-close");
        try{await startingView;throw new Exception("FAIL retired startup request sent");}
        catch(PluginException error){Check(error.Code=="view-closed","view retired during startup cannot send a late event after handshake");}
    }
}
