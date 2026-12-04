using System.Text.Json.Nodes;
using BrimDeck.PluginSdk;

string mode = File.Exists(Path.Combine(AppContext.BaseDirectory, "fixture-mode.txt")) ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixture-mode.txt")) : "normal";
if (mode == "delay") await Task.Delay(3000);
if (mode == "broken") return 17;
await PluginProcess.RunAsync(new Worker(mode));
return 0;

sealed class Worker(string mode) : PluginBase
{
    private PluginContext _host = null!;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,int> _viewCounts = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> _editorInputs = new();
    public override async Task ViewAsync(PluginViewEvent view, CancellationToken cancellation)
    {
        if(view.Event=="closed"){_viewCounts.TryRemove(view.ViewInstanceId,out _);return;}
        if(view.Event=="delayed")
        {
            string gate=view.Payload!["gate"]!.GetValue<string>();File.WriteAllText(gate+".started","");
            while(!File.Exists(gate+".release"))await Task.Delay(10,cancellation);
            _viewCounts.AddOrUpdate(view.ViewInstanceId,1,(_,old)=>old+1);
        }
        int count = _viewCounts.GetOrAdd(view.ViewInstanceId,0);
        if(view.Event=="increment") count=_viewCounts.AddOrUpdate(view.ViewInstanceId,1,(_,old)=>old+1);
        if(view.Event=="oversize") { await _host.UpdateViewAsync(view.ViewInstanceId,view.Generation,JsonValue.Create(new string('x',PluginLimits.MessageBytes))!,cancellation);return; }
        await _host.UpdateViewAsync(view.ViewInstanceId,view.Event=="stale"?view.Generation-1:view.Generation,
            new JsonObject { ["count"]=count,["instance"]=view.ViewInstanceId,["contribution"]=view.ContributionId },cancellation);
    }
    public override async Task InitializeAsync(PluginContext context, CancellationToken cancellation)
    {
        _host = context;
        if (!mode.StartsWith("migrate")) return;
        var settings = await context.ReadSettingsAsync(cancellation);
        settings["schema"] = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixture-version.txt"));
        await context.WriteSettingsAsync(settings, cancellation);
        await context.WriteCredentialAsync("api-key", "candidate-key", cancellation);
        if (mode == "migrate-fail") throw new PluginException("migration-failed", "migration-failed");
    }
    public override async Task<JsonNode?> ExecuteAsync(string command, JsonNode? arguments, CancellationToken cancellation)
    {
        switch (arguments?["mode"]?.GetValue<string>())
        {
            case "toggle": await _host.TogglePageAsync("fixture.worker.page", cancellation); break;
            case "settings":
                await _host.ShowSettingsAsync(arguments?["target"]?.GetValue<string>() ?? "", cancellation);
                break;
            case "crash": Environment.Exit(18); break;
            case "hang": await Task.Delay(Timeout.Infinite); break;
            case "cancel": await Task.Delay(Timeout.Infinite, cancellation); break;
        }
        return new JsonObject { ["pid"] = Environment.ProcessId,
            ["version"] = File.Exists(Path.Combine(AppContext.BaseDirectory, "fixture-version.txt")) ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixture-version.txt")) : "1.0.0" };
    }
    public override async Task PageAsync(PluginPageEvent page, CancellationToken cancellation)
    {
        if(mode=="renderer")
        {
            if(page.ContributionId.EndsWith(".settings",StringComparison.Ordinal))return;
            if(page.ControlId=="settings"&&page.Event=="click") { await _host.ShowSettingsAsync(page.ContributionId[..^5]+".settings",cancellation);return; }
            string source=_editorInputs.GetOrAdd(page.PageInstanceId,"Good design makes everyday tasks feel effortless.\n\nA clear hierarchy helps you focus on what matters.");
            if(page.ControlId=="fixture-append")
            {await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("target","\nAdditional streamed line",Append:true)],cancellation);return;}
            if(page.ControlId=="fixture-reset")
            {await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("source","Good design makes everyday tasks feel effortless.\n\nA clear hierarchy helps you focus on what matters."),new("target","好的设计，让日常操作变得轻松自然。\n\n清晰的层级，帮助你专注于真正重要的内容。")],cancellation);return;}
            if(page.Event=="edit"&&page.ControlId=="source")
            {
                source=page.Value??"";_editorInputs[page.PageInstanceId]=source;
                await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("source",source),new("target",""){Tone="neutral"}],cancellation);
                await Task.Delay(30,cancellation);
                await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("target","Stream: ",Append:true)],cancellation);
                await Task.Delay(30,cancellation);
                await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("target",source,Append:true)],cancellation);return;
            }
            if(page.Event=="click"&&page.ControlId=="capture")
            {await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("target","Service unavailable\n\nCheck the service address or open settings."){Tone="muted"},new("connection","Disconnected"){Tone="negative"},new("capture"){Visible=false}],cancellation);return;}
            if(page.Event=="snapshot" && _editorInputs.TryAdd("initialized:"+page.PageInstanceId,"yes"))
                await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("source",source),new("target","好的设计，让日常操作变得轻松自然。\n\n清晰的层级，帮助你专注于真正重要的内容。"),new("connection","Connected"){Tone="positive"}],cancellation);
            return;
        }
        if (page.ControlId is "presentation" or "stale-presentation")
        {
            if (page.ControlId == "stale-presentation")
            {
                await _host.UpdateAsync(page.PageInstanceId, page.Generation - 1,
                    System.Text.Json.JsonSerializer.Deserialize<PluginControlUpdate[]>("""[{"id":"output","value":"stale","tone":"negative","visible":true}]""", PluginJson.Options)!, cancellation);
                return;
            }
            await _host.UpdateAsync(page.PageInstanceId, page.Generation,
                System.Text.Json.JsonSerializer.Deserialize<PluginControlUpdate[]>("""[{"id":"output","value":"first","tone":"positive","visible":true}]""", PluginJson.Options)!, cancellation);
            await _host.UpdateAsync(page.PageInstanceId, page.Generation,
                System.Text.Json.JsonSerializer.Deserialize<PluginControlUpdate[]>("""[{"id":"output","value":"+second","append":true,"enabled":false,"tone":"muted","visible":false}]""", PluginJson.Options)!, cancellation);
            return;
        }
        await _host.UpdateAsync(page.PageInstanceId, page.Generation, [new("output", page.PageInstanceId), new("pid", Environment.ProcessId.ToString())], cancellation);
        if (page.ControlId == "race") await _host.UpdateAsync(page.PageInstanceId, page.Generation, [new("output", "new")], cancellation);
    }
}
