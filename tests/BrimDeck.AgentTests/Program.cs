using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using BrimDeck.Protocol;
using AgentPlugin = BrimDeck.Agent.AgentPlugin;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        Exception? failure = null;
        dispatcher.InvokeAsync(async () =>
        {
            try { if (args is ["--prompts"]) await CheckPromptRun(); else await Check(); }
            catch (Exception error) { failure = error; }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        });
        Dispatcher.Run();
        if (failure != null) { Console.Error.WriteLine(failure); return 1; }
        return 0;
    }

    private static async Task Check()
    {
        var data = Directory.CreateTempSubdirectory("BrimDeck-agent-").FullName;
        try
        {
            CheckNativeChatSources(data);
            await Check(data);
            await CheckNoticeSettings(data);
        }
        finally { Directory.Delete(data, recursive: true); }
    }

    private static async Task Check(string data)
    {
        int count = 0;
        void Assert(bool value, string label)
        {
            if (!value) throw new Exception(label);
            Console.WriteLine("PASS " + label); count++;
        }
        var settings = new DeckSettings { NoticeIsland = false, NoticesPage = false, NoticeHistory = false };
        var store = new Store();
        await using var runtime = new PluginRuntime(new Version(1, 4, 0), store);
        PluginDefinition Define(string file, Func<IOfficialPlugin> factory) =>
            new(JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!, factory);
        runtime.Load([Define("agent.json", () => new AgentPlugin()), Define("notices.json", () => new BrimDeck.Notices.NoticesPlugin())]);
        const string compact = "brimdeck.agent.compact", service = "brimdeck.agent.pipe", noticeId = "brimdeck.notices.pipe";
        IAgentDesktop Agent() => runtime.GetProvider<IAgentDesktop>(service)!;
        INoticesDesktop Notices() => runtime.GetProvider<INoticesDesktop>(noticeId)!;
        bool history = true;
        NoticeInput? shownNotice = null;
        void BindAgent() => Agent().Bind(new(data, () => 24, () => history, _ => { }, key => Notices()?.CloseAsk(key)));
        BindAgent();
        Notices().Bind(new(() => settings, Dispatcher.CurrentDispatcher, data, input => shownNotice = input, _ => { }, (_, _) => null, _ => null)
            { Agent = () => Agent() });
        settings.NoticeIsland = true; // Enable intake after binding, with native sources off for this isolated check.
        var name = "BrimDeck-AgentTests-" + Guid.NewGuid().ToString("N");
        using var router = new SharedNoticePipe(name);
        var noticeHandler = runtime.GetProvider<INoticeMessageHandler>(noticeId)!;
        var notices = router.Register(noticeHandler.Routes, noticeHandler.HandleAsync);
        IDisposable AddAgent() => router.Register(Agent().Routes, Agent().HandleAsync);
        var agents = AddAgent();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        async Task<NamedPipeClientStream> Connect()
        {
            var stream = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await stream.ConnectAsync(3000, token); return stream; } catch { stream.Dispose(); throw; }
        }
        async Task<NoticeMessage> Send(NamedPipeClientStream client, NoticeMessage message)
        {
            await NoticeFrames.WriteAsync(client, message, token);
            return await NoticeFrames.ReadMessageAsync(client, token) ?? throw new IOException("Missing reply.");
        }
        using var connection = await Connect();
        using var sample = JsonDocument.Parse("""{"session_id":"real-hook","hook_event_name":"PermissionRequest","tool_name":"Read","tool_input":{"file_path":"hello.txt"}}""");
        AgentHookPlan Hook(string id = "claude") => AgentHook.Plan(AgentHookFormats.Claude, id, "Fixture tool", sample.RootElement, chinese: false);
        var plan = Hook();
        var ask = plan.Ask!;
        Assert((await Send(connection, plan.Report!)).Result == NoticeResults.Accepted && Agent().Active.Single().State == AgentState.Approval,
            "real hook frames update the agent package over the shared pipe");
        var font = new FontFamily("Segoe UI");
        var request = new DesktopViewRequest(new(), 1, PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!), false, null, (c, _) => c, font, _ => font)
            { ProfileId = Guid.NewGuid().ToString() };
        var compactFactory = runtime.GetProvider<IDesktopViewFactory>(compact)!;
        Assert(compactFactory.CreateView(compact, request) is CompactWords shown && shown.Text.Contains("Fixture tool"),
            "agent package renders its active session");
        var form = (StackPanel)compactFactory.CreateView("brimdeck.agent.settings", request)!;
        var toggle = form.Children.OfType<CheckBox>().First();
        toggle.IsChecked = false; toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Assert((bool?)store.Read("brimdeck.agent", request.ProfileId)?["NoticeStripAgents"] == false,
            "agent settings use the current profile");
        using (var waiting = await Connect())
        {
            Assert((await Send(waiting, ask)).Waiting == true, "notice package waits for an explicit hook decision");
            var view = runtime.GetProvider<IDesktopViewFactory>(noticeId)!.CreateView("brimdeck.notices.page", request)!;
            var choice = Children(view).OfType<Button>().Single(b => Equals(b.Content, "Deny"));
            choice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var reply = await NoticeFrames.ReadMessageAsync(waiting, token);
            Assert(reply is { Result: NoticeWaits.Action, ActionKey: AgentHook.Deny } && plan.Reply(reply)?.Contains("deny") == true &&
                Agent().All.Single().State == AgentState.Working, "clicking Deny on the notice page reaches the original tool and updates its session");
        }
        await Send(connection, plan.Report!);
        using (var waiting = await Connect())
        {
            var handoff = Hook("commandcode");
            store.Write("brimdeck.agent", null, new JsonObject { ["AgentApprovalsHeld"] = new JsonArray("commandcode") });
            await Send(connection, handoff.Report!);
            var terminal = handoff.Ask!;
            Assert((await Send(waiting, terminal)).Waiting == true, "hook waits before handoff to its terminal");
            var title = terminal.Actions!.Single(a => a.Key == AgentHook.Terminal).Label;
            var displayKey = shownNotice!.InstanceKey;
            var action = Notices().PresentationActions(displayKey).Single(item => item.Label == title);
            await action.Invoke();
            var result = await NoticeFrames.ReadMessageAsync(waiting, token);
            Assert(result?.ActionKey == AgentHook.Terminal && handoff.Reply(result) == null && Agent().All.Single(s => s.Harness == "commandcode").State == AgentState.Approval,
                "the live presentation hands a decision back to the tool and leaves its session waiting");
            await action.Invoke();
            Assert(Notices().PresentationActions(displayKey).Count == 0,
                "completed presentation actions cannot be reused");
        }
        using (var waiting = await Connect())
        {
            var timed = Hook("commandcode");
            var globals = store.Read("brimdeck.agent", null)?.AsObject() ?? new();
            globals["AgentApprovalsHeld"] = new JsonArray("commandcode");
            var style = AgentStyle.Default(); style.Approval.Look.Seconds = 1;
            globals["AgentStyles"] = JsonSerializer.SerializeToNode(new[] { style });
            store.Write("brimdeck.agent", null, globals);
            Assert((await Send(waiting, timed.Ask!)).Waiting == true, "held approval observes plugin timeout settings");
            var result = await NoticeFrames.ReadMessageAsync(waiting, token);
            Assert(result?.Result == NoticeWaits.Expired && timed.Reply(result) == null, "expired approval returns no decision to the original tool");
        }
        using (var waiting = await Connect())
        {
            Assert((await Send(waiting, Hook().Ask!)).Waiting == true, "second approval is held");
            agents.Dispose(); await runtime.SetEnabledAsync("brimdeck.agent", false);
            var ended = await NoticeFrames.ReadMessageAsync(waiting, token);
            Assert(ended?.Result == NoticeWaits.Dismissed && plan.Reply(ended) == null, "disabling agent cannot approve a pending request");
        }
        var archived = Path.Combine(data, "agents", "notices.dat");
        Assert(File.Exists(archived) && !Encoding.UTF8.GetString(File.ReadAllBytes(archived)).Contains("real-hook"), "agent flushes private encrypted history on unload");
        Assert((await Send(connection, new() { Type = NoticeTypes.Status })).Result == NoticeResults.Accepted, "notifications stay available while agent is off");
        await runtime.SetEnabledAsync("brimdeck.agent", true); BindAgent(); agents = AddAgent();
        Assert(Agent().All.All(s => s.State == AgentState.Working), "restoring history does not restore an outstanding approval");
        notices.Dispose(); await runtime.SetEnabledAsync("brimdeck.notices", false);
        Assert((await Send(connection, plan.Report!)).Result == NoticeResults.Accepted && Agent().Active.Any(s => s.Harness == "claude" && s.State == AgentState.Approval),
            "existing hook reports without any notification plugin");
        Assert((await Send(connection, plan.Ask!)).Detail == "notices-off", "missing notice plugin cannot grant approval");
        Assert(runtime.GetProvider<IDesktopViewFactory>(compact)!.CreateView(compact, request) is CompactWords solo && solo.Text.Contains("Fixture tool"),
            "collapsed sessions update in an agent-only installation");
        var scoped = Agent();
        history = false; BindAgent();
        Assert(!File.Exists(archived), "turning history off removes this package's encrypted record");
        agents.Dispose(); await runtime.SetEnabledAsync("brimdeck.agent", false);
        Assert((await scoped.HandleAsync(plan.Report!, token)).Reply.Result == NoticeResults.Rejected, "retired handler rejects late hook reports");
        Console.WriteLine($"{count} agent package checks passed.");
    }

    private static IEnumerable<DependencyObject> Children(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Children(child)) yield return descendant;
        }
    }

    private sealed class Store : IPluginSettingsStore
    {
        private readonly Dictionary<(string, string?), JsonNode?> _values = [];
        public Action<string, string?, JsonNode?>? OnWrite { get; init; }
        public JsonNode? Read(string pluginId, string? profileId) => _values.GetValueOrDefault((pluginId, profileId))?.DeepClone();
        public void Write(string pluginId, string? profileId, JsonNode? value)
        {
            _values[(pluginId, profileId)] = value?.DeepClone();
            OnWrite?.Invoke(pluginId, profileId, value);
        }
    }
}
