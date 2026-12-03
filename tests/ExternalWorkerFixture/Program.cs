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
            case "crash": Environment.Exit(18); break;
            case "hang": await Task.Delay(Timeout.Infinite); break;
            case "cancel": await Task.Delay(Timeout.Infinite, cancellation); break;
        }
        return new JsonObject { ["pid"] = Environment.ProcessId,
            ["version"] = File.Exists(Path.Combine(AppContext.BaseDirectory, "fixture-version.txt")) ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixture-version.txt")) : "1.0.0" };
    }
    public override async Task PageAsync(PluginPageEvent page, CancellationToken cancellation)
    {
        await _host.UpdateAsync(page.PageInstanceId, page.Generation, [new("output", page.PageInstanceId), new("pid", Environment.ProcessId.ToString())], cancellation);
        if (page.ControlId == "race") await _host.UpdateAsync(page.PageInstanceId, page.Generation, [new("output", "new")], cancellation);
    }
}
