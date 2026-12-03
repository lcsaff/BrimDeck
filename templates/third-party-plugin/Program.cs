using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using BrimDeck.PluginSdk;

await PluginProcess.RunAsync(new Counter());

sealed class Counter : PluginBase
{
    private PluginContext _host = null!;
    private int _count;
    private readonly ConcurrentDictionary<string, string> _input = new();
    public override async Task InitializeAsync(PluginContext context, CancellationToken cancellation)
    {
        _host = context;
        _count = (await context.ReadSettingsAsync(cancellation))["count"]?.GetValue<int>() ?? 0;
    }
    public override async Task<JsonNode?> ExecuteAsync(string command, JsonNode? arguments, CancellationToken cancellation)
    {
        if (command != "example.counter.increment") return null;
        int value = Interlocked.Increment(ref _count);
        await _host.WriteSettingsAsync(new JsonObject { ["count"] = value }, cancellation);
        return JsonValue.Create(value);
    }
    public override async Task PageAsync(PluginPageEvent page, CancellationToken cancellation)
    {
        if (page.ControlId == "input" && page.Event == "edit") _input[page.PageInstanceId] = page.Value ?? "";
        if (page.ControlId == "increment" && page.Event == "click")
        {
            await ExecuteAsync("example.counter.increment", null, cancellation);
            await _host.UpdateAsync(page.PageInstanceId, page.Generation, [new("output", "")], cancellation);
            await _host.UpdateAsync(page.PageInstanceId, page.Generation, [new("output", "Count: ", Append: true)], cancellation);
            await Task.Delay(50, cancellation);
            await _host.UpdateAsync(page.PageInstanceId, page.Generation, [new("output", $"{_count}\n", Append: true)], cancellation);
        }
        await _host.UpdateAsync(page.PageInstanceId, page.Generation,
            [new("input", _input.GetValueOrDefault(page.PageInstanceId, "")), new("output", $"Count: {_count}\n")], cancellation);
    }
}
