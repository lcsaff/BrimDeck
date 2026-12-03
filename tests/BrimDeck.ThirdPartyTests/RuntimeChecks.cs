using System.Text.Json.Nodes;
using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;

internal static partial class Program
{
    static partial void RegisterRuntime(Dictionary<string, Func<Task>> groups) => groups["runtime"] = Runtime;
    private static string WorkerDirectory => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../ExternalWorkerFixture/bin/Release/net10.0"));
    private static BrimDeck.PluginSdk.PluginManifest WorkerManifest(string id = "fixture.worker", string version = "1.0.0") => new()
    {
        Id = id, Version = version, Name = "Worker", Author = "Acceptance", Entry = "ExternalWorkerFixture.exe", Protocol = new(1, 1),
        Contributions = [new() { Id = id + ".run", Kind = "command", Title = "Run" }, new() { Id = id + ".page", Kind = "page", Title = "Page" }]
    };
    private sealed class MemorySettings : IPluginSettingsStore
    {
        private readonly Dictionary<string, JsonNode?> _data = [];
        public JsonNode? Read(string pluginId, string? profileId) => _data.GetValueOrDefault(pluginId)?.DeepClone();
        public void Write(string pluginId, string? profileId, JsonNode? value) => _data[pluginId] = value?.DeepClone();
    }
    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!predicate()) await Task.Delay(20, timeout.Token);
    }

    private static async Task Runtime()
    {
        await LateResults();
        var services = new RecordingServices();
        await using var runtime = new PluginRuntime(new Version(1, 0), new MemorySettings());
        await runtime.LoadAsync([ExternalPluginSession.Definition(WorkerManifest(), WorkerDirectory, services)]);
        var session = runtime.GetPackageProvider<ExternalPluginSession>("fixture.worker")!;
        Check(session.ProcessId is null && runtime.Contributions.Count == 2, "external metadata registration is lazy");
        var first = runtime.ExecuteAsync("fixture.worker.run").AsTask();
        var second = session.PageAsync(new("fixture.worker.page", "window-a", "snapshot"));
        await Task.WhenAll(first, second);
        Check(first.Result.Success && first.Result.Value?["pid"]?.GetValue<int>().ToString() == second.Result["pid"]?.GetValue<string>(), "first command and first page share one process startup");
        var other = await session.PageAsync(new("fixture.worker.page", "window-b", "snapshot"));
        Check(second.Result["output"]?.GetValue<string>() == "window-a" && other["output"]?.GetValue<string>() == "window-b", "page requests are routed by window instance");
        var raced = await session.PageMessageAsync(new("fixture.worker.page", "race-window", "snapshot", "race"));
        Check(raced.Payload?["output"]?.GetValue<string>() == "new" && raced.Sequence > 0, "snapshot and sequence describe the same streamed state");
        await runtime.ExecuteAsync("fixture.worker.run", new JsonObject { ["mode"] = "toggle" });
        Check(services.Type == "show-page" && services.Payload?["toggle"]?.GetValue<bool>() == true, "SDK can toggle an owned host page from a hotkey command");
        int pid = session.ProcessId!.Value;
        using (var cancel = new CancellationTokenSource(100))
        {
            var reply = await runtime.ExecuteAsync("fixture.worker.run", new JsonObject { ["mode"] = "cancel" }, cancel.Token);
            Check(!reply.Success && (await runtime.ExecuteAsync("fixture.worker.run")).Success, "cooperative cancellation keeps session usable");
        }
        await runtime.SetEnabledAsync("fixture.worker", false);
        Check(runtime.Contributions.Count == 0 && !IsRunning(pid), "disable withdraws entries and reaps child");
        await runtime.SetEnabledAsync("fixture.worker", true);
        session = runtime.GetPackageProvider<ExternalPluginSession>("fixture.worker")!;
        await runtime.ExecuteAsync("fixture.worker.run", new JsonObject { ["mode"] = "crash" });
        await Until(() => runtime.Contributions.Count == 0);
        Console.WriteLine("Crash withdrawal state: " + runtime.Plugins.Single());
        await Until(() => runtime.Plugins.Single().Status != PluginStatus.Stopping);
        Check(runtime.Plugins.Single().Status == PluginStatus.Failed, "abnormal child exit withdraws the activation");

        using var temp = new TempDirectory();
        foreach (var file in Directory.GetFiles(WorkerDirectory)) File.Copy(file, Path.Combine(temp.Path, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(temp.Path, "fixture-mode.txt"), "delay");
        await using var delayed = new PluginRuntime(new Version(1, 0), new MemorySettings());
        await delayed.LoadAsync([ExternalPluginSession.Definition(WorkerManifest(), temp.Path)]);
        var starting = delayed.ExecuteAsync("fixture.worker.run").AsTask();
        await Until(() => delayed.GetPackageProvider<ExternalPluginSession>("fixture.worker")?.ProcessId is not null);
        int delayedPid = delayed.GetPackageProvider<ExternalPluginSession>("fixture.worker")!.ProcessId!.Value;
        await delayed.SetEnabledAsync("fixture.worker", false).WaitAsync(TimeSpan.FromSeconds(6));
        await starting;
        Check(!IsRunning(delayedPid) && delayed.Contributions.Count == 0, "disable during delayed handshake cancels startup outside management lock");

        await using var hanging = new PluginRuntime(new Version(1, 0), new MemorySettings());
        await hanging.LoadAsync([
            ExternalPluginSession.Definition(WorkerManifest(), WorkerDirectory, requestTimeout: TimeSpan.FromMilliseconds(300)),
            ExternalPluginSession.Definition(WorkerManifest("fixture.other"), WorkerDirectory)]);
        var stalled = hanging.ExecuteAsync("fixture.worker.run", new JsonObject { ["mode"] = "hang" }).AsTask();
        Check((await hanging.ExecuteAsync("fixture.other.run")).Success, "another plugin remains responsive during a hung command");
        Check(!(await stalled).Success, "never-returning command has bounded timeout");
        await Until(() => !hanging.Contributions.Any(c => c.PluginId == "fixture.worker"));
        Check(hanging.Contributions.Count == 2, "timeout retires only the faulty plugin");
    }
    private static bool IsRunning(int pid)
    { try { using var process = System.Diagnostics.Process.GetProcessById(pid); return !process.HasExited; } catch (ArgumentException) { return false; } }
    private sealed class RecordingServices : IExternalPluginServices
    {
        public string? Type; public JsonNode? Payload;
        public Task<JsonNode?> RequestAsync(string packageId, string type, JsonNode? payload, CancellationToken cancellation)
        { Type = type; Payload = payload?.DeepClone(); return Task.FromResult<JsonNode?>(null); }
    }

    private static async Task LateResults()
    {
        string name = "BrimDeck.Test." + Guid.NewGuid().ToString("N"), activation = Guid.NewGuid().ToString("N");
        using var pipe = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(WorkerDirectory, "ExternalWorkerFixture.exe")) { UseShellExecute = false, CreateNoWindow = true };
        start.Environment["BRIMDECK_PIPE"] = name; start.Environment["BRIMDECK_TOKEN"] = "fixture"; start.Environment["BRIMDECK_ACTIVATION"] = activation;
        using var process = System.Diagnostics.Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            await pipe.WaitForConnectionAsync(timeout.Token); await PluginWire.ReadAsync(pipe, timeout.Token);
            await PluginWire.WriteAsync(pipe, new() { Type = "welcome", ActivationId = activation }, timeout.Token);
            await PluginWire.WriteAsync(pipe, new() { Type = "result", ActivationId = activation, RequestId = "expired" }, timeout.Token);
            await PluginWire.WriteAsync(pipe, new() { Type = "command", ActivationId = activation, RequestId = "probe", Payload = new JsonObject { ["id"] = "fixture.worker.run" } }, timeout.Token);
            var response = await PluginWire.ReadAsync(pipe, timeout.Token);
            Check(response?.RequestId == "probe", "expired result is dropped rather than answered as a new request");
        }
        finally { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); }
    }
}
