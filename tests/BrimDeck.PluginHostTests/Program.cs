using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

var checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
    Console.WriteLine("PASS: " + message);
}

var store = new MemorySettings();
var events = new List<string>();
var requests = new List<PluginView>();
var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
IPluginContext? serving = null;
CancellationToken executing = default;
var attached = new List<string>();
using var host = new PluginRuntime(new Version(1, 0), store, attach: (context, _) => attached.Add(context.PluginId));
PluginDefinition Define(string id, Func<IOfficialPlugin> factory, string[]? contributions = null, params PluginDependency[] dependencies)
    => new(new(id, "1.2.0", "1.0", "1.0.9", "plugin.dll", "Fixture", contributions ?? [], dependencies), factory);
var service = Define("service", () => new Fixture(ctx => {
    serving = ctx;
    ctx.Own(new OnDispose(() => events.Add("service stopped")));
    ctx.Register(new("service.run", ContributionKind.Command, "Run"));
    ctx.Register(new("service.page", ContributionKind.Page, "Page"));
    ctx.WriteSettings(null, JsonValue.Create("global"));
    ctx.WriteSettings("display-a", JsonValue.Create("local"));
    events.Add("service started");
}, requests.Add, async token => {
    executing = token;
    await finish.Task;
    return new(true);
}), ["service.run", "service.page"]);
var child = Define("child", () => new Fixture(ctx => {
    events.Add("child started");
    ctx.Own(new OnDispose(() => events.Add("child stopped")));
}), [], new PluginDependency("service", "1.1"));
var faulty = Define("broken", () => new Fixture(ctx => {
    ctx.Register(new("broken.page", ContributionKind.Page, "Temporary"));
    Check(host.Contributions.All(c => c.PluginId != "broken"), "partial registration stays private during startup");
    ctx.Own(new OnDispose(() => events.Add("failure cleaned")));
    throw new IOException("fixture refused");
}), ["broken.page"]);
PluginDefinition Never(string id, params PluginDependency[] deps) =>
    Define(id, () => throw new Exception("Invalid plugin was constructed"), [], deps);
var tooNew = Never("future");
host.Load([child, faulty, service, Never("duplicate"), Never("duplicate"), Never("cycle-a", new PluginDependency("cycle-b", "1.0")),
    Never("cycle-b", new PluginDependency("cycle-a", "1.0")), Never("dependent", new PluginDependency("broken", "1.0")),
    Never("missing", new PluginDependency("absent", "1.0")), Never("out-of-range", new PluginDependency("service", "2.0")),
    tooNew with { Manifest = tooNew.Manifest with { MinHostVersion = "2.0", MaxHostVersion = "2.1" } }]);
PluginInfo Status(string id) => host.Plugins.Single(p => p.Id == id);
Check(attached.SequenceEqual(["service", "child"]), "the shell attaches successful activations in dependency order before exposure");
Check(events.IndexOf("child started") > events.IndexOf("service started") && Status("child").Status == PluginStatus.Active, "dependencies activate before consumers");
Check(Status("broken").Error?.Contains("fixture refused") == true && events.Contains("failure cleaned") && host.Contributions.Count == 2, "failed startup revokes all contributions and cleans listeners");
foreach (var id in new[] { "duplicate", "cycle-a", "cycle-b", "missing", "future", "dependent", "out-of-range" })
    Check(Status(id).Status is PluginStatus.Failed or PluginStatus.Unavailable && !string.IsNullOrWhiteSpace(Status(id).Error), "identified unavailable plugin " + id);
Check(serving!.ReadSettings(null)!.GetValue<string>() == "global" && serving.ReadSettings("display-a")!.GetValue<string>() == "local", "plugin settings carry their owner and scope");
host.SetViewVisible("service.page", "left", "first", true);
host.SetViewVisible("service.page", "left", "first", true);
host.SetViewVisible("service.page", "right", "second", true);
host.RemoveWindow("left");
Check(requests.Count == 3 && requests[^1] == new PluginView("service.page", "left", "first", false), "each window releases only its own visible view");
var pending = host.ExecuteAsync("service.run").AsTask();
var disabling = host.SetEnabledAsync("service", false);
await Task.Yield();
Check(executing.IsCancellationRequested && serving.Lifetime.IsCancellationRequested, "disable cancels pending commands and the app-level instance");
serving.Publish("service.page", JsonValue.Create("stale"));
finish.SetResult();
await disabling;
Check(events.IndexOf("child stopped") < events.IndexOf("service stopped") && requests[^1] == new PluginView("service.page", "right", "second", false), "disable first retires dependents and sends final hides");
Check(Status("child").Enabled && Status("child").Status == PluginStatus.Unavailable, "dependent keeps the user's selection");
Check(!(await pending).Success && host.Contributions.Count == 0 && !(await host.ExecuteAsync("service.run")).Success, "late command and state cannot restore disabled contributions");
await host.SetEnabledAsync("service", true);
Check(Status("child").Status == PluginStatus.Active && host.Contributions.Count == 2, "reenabling restarts enabled dependents once");
var previous = serving;
await host.RemovePackageAsync("service");
Check(Status("child").Enabled && Status("child").Error?.Contains("Missing required plugin 'service'") == true,
    "uninstall withdraws the package and leaves its consumer waiting");
await host.AddPackageAsync(service, enabled: true);
Check(Status("child").Status == PluginStatus.Active && !ReferenceEquals(previous, serving),
    "reinstall creates a fresh instance and restarts its enabled consumer");
previous!.WriteSettings(null, JsonValue.Create("expired"));
Check(store.Read("service", null)!.GetValue<string>() == "global", "removed activations cannot overwrite settings");

int disposals = 0, activations = 0;
var retry = Define("retry", () => new Fixture(ctx =>
{
    activations++;
    ctx.Own(new OnDispose(() => { if (++disposals == 1) throw new IOException("resource busy"); }));
    ctx.Register(new("retry.page", ContributionKind.Page, "Retry"));
}), ["retry.page"]);
await host.AddPackageAsync(retry, enabled: true);
await host.SetEnabledAsync("retry", false);
Check(Status("retry").Status == PluginStatus.Failed && host.Contributions.All(c => c.PluginId != "retry"),
    "failed cleanup is visible after entrances are withdrawn");
await host.SetEnabledAsync("retry", true);
Check(disposals == 2 && activations == 2 && Status("retry").Status == PluginStatus.Active,
    "retry finishes old cleanup before creating an activation");

var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var drainingPlugin = Define("drain", () => new Fixture(ctx =>
{
    ctx.Track(draining.Task);
    ctx.Register(new("drain.page", ContributionKind.Page, "Drain"));
}), ["drain.page"]);
await host.AddPackageAsync(drainingPlugin, enabled: true);
int observerNotices = 0;
host.Changed += () => throw new InvalidOperationException("broken host observer");
host.Changed += () => observerNotices++;
var removing = host.RemovePackageAsync("drain");
Check(!removing.IsCompleted && host.Contributions.All(c => c.PluginId != "drain"),
    "uninstall waits for tracked tasks after immediately withdrawing their contributions");
draining.SetResult();
await removing;
Check(host.Plugins.All(p => p.Id != "drain"), "completed cleanup removes the runtime entry");
Check(observerNotices >= 2, "an observer exception cannot interrupt withdrawal or notify only the first observer");
host.Dispose();
Check(host.Contributions.Count == 0 && store.Read("service", "display-a")?.GetValue<string>() == "local", "shutdown clears entrances and preserves scoped data");
Console.WriteLine($"{checks} plugin runtime checks passed.");

sealed class Fixture(Action<IPluginContext> start, Action<PluginView>? visibility = null, Func<CancellationToken, Task<PluginCommandResult>>? command = null)
    : IOfficialPlugin, IPluginViews, IPluginCommands
{
    public void Activate(IPluginContext context) => start(context);
    public void VisibilityChanged(PluginView view) => visibility?.Invoke(view);
    public async ValueTask<PluginCommandResult> ExecuteAsync(string contributionId, JsonNode? arguments, CancellationToken cancellation) =>
        command is null ? new(true) : await command(cancellation);
}

sealed class OnDispose(Action cleanup) : IDisposable
{
    public void Dispose() => cleanup();
}

sealed class MemorySettings : IPluginSettingsStore
{
    private readonly Dictionary<(string, string?), JsonNode?> values = [];
    public JsonNode? Read(string pluginId, string? profileId) => values.GetValueOrDefault((pluginId, profileId));
    public void Write(string pluginId, string? profileId, JsonNode? value) => values[(pluginId, profileId)] = value;
}
