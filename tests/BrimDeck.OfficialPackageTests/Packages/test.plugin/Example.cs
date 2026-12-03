#nullable enable
using System;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using BrimDeck.PluginContracts;

namespace Fixture;

public sealed class Example : IOfficialPlugin, IPluginCommands
{
    private IPluginContext? _context;
    public void Activate(IPluginContext context)
    {
        _context = context;
        if (context.PluginId == "test.plugin")
            context.Register(new("test.plugin.asset", ContributionKind.Command, "Read asset"));
    }
    public override string ToString() => FixturePrivate.PrivateValue.Read();

    public ValueTask<PluginCommandResult> ExecuteAsync(string id, JsonNode? args, CancellationToken cancellation)
    {
        string path = args?.GetValue<string>() ?? "asset.txt";
        var data = _context!.ReadResource(path);
        // Modifying the copy given to a plugin cannot affect the next read.
        Array.Clear(data);
        string text = Encoding.UTF8.GetString(_context.ReadResource(path)).Trim();
        return ValueTask.FromResult(new PluginCommandResult(true, Value: JsonValue.Create(text)));
    }
}
