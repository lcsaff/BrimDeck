using System.Text.Json;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginHost;
using BrimDeck.PluginContracts;
using BrimDeck.Protocol;
using AgentPlugin = BrimDeck.Agent.AgentPlugin;

internal static partial class Program
{
    private static async Task CheckPromptRun()
    {
        var directory = System.IO.Directory.CreateTempSubdirectory("BrimDeck-prompt-checks-");
        try { await CheckPrompts(directory.FullName); CheckNativeChatSources(directory.FullName); }
        finally { directory.Delete(true); }
    }

    private static async Task CheckPrompts(string directory)
    {
        var notices = new List<NoticeInput>();
        await using var runtime = new PluginRuntime(new Version(1, 4, 0), new Store());
        var manifest = JsonSerializer.Deserialize<PluginManifest>(System.IO.File.ReadAllText(
            System.IO.Path.Combine(AppContext.BaseDirectory, "agent.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        runtime.Load([new(manifest, () => new AgentPlugin())]);
        var agent = runtime.GetProvider<IAgentDesktop>("brimdeck.agent.pipe")!;
        agent.Bind(new(directory, () => 24, () => false, notices.Add, _ => { }));
        void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }
        Task Report(string state, string title = "", string session = "prompt-session") => agent.HandleAsync(
            new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude", Session = session,
                State = state, Title = title }, CancellationToken.None);

        await Report(AgentSessionStates.Started);
        Check(notices.Count == 0, "a new terminal waits for its first prompt before showing a session notice");
        await Report(AgentSessionStates.Working, "Fix the login form");
        Check(notices is [{ Body: "Fix the login form" }], "the first prompt carries its actual words");
        string firstTitle = notices[0].Title;
        await Report(AgentSessionStates.Working, "Fix the login form");
        Check(notices.Count == 1, "repeated model calls within one prompt show it once");
        await Report(AgentSessionStates.Done);
        await Report(AgentSessionStates.Working, "Fix the login form");
        Check(notices.Count == 2 && notices[1].Body == "Fix the login form" && notices[1].Title != firstTitle,
            "the same words in a later turn show a new prompt notice");
        await Report(AgentSessionStates.Started, session: "empty-session");
        await Report(AgentSessionStates.Done, session: "empty-session");
        Check(notices.Count == 2, "a terminal ending before work shows no start notice");
        await Report(AgentSessionStates.Started, session: "no-hook-prompt");
        await Report(AgentSessionStates.Approval, session: "no-hook-prompt");
        Check(notices.Count == 3 && notices[2].Body.Length == 0, "work without prompt text still announces its first activity");
        agent.Clear();
        await Report(AgentSessionStates.Working, "After clear");
        Check(notices.Count == 4 && notices[3].Title == notices[1].Title, "clearing sessions also clears delayed start state");
    }
}
