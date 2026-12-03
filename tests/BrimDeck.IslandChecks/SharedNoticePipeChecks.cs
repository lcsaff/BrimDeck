using System.IO;
using System.IO.Pipes;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.Protocol;

internal static class SharedNoticePipeChecks
{
    internal static async Task<int> Run()
    {
        var name = "BrimDeck-test-" + Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var token = timeout.Token;
        using var router = new SharedNoticePipe(name);
        int count = 0, abandoned = 0;
        var action = new TaskCompletionSource<NoticeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<NoticePipeReply> Notify(NoticeMessage message, CancellationToken lifetime)
        {
            var reply = NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
            if (message.Wait != true) return Task.FromResult(new NoticePipeReply(reply));
            reply.Waiting = true;
            return Task.FromResult(new NoticePipeReply(reply, action.Task, () => Interlocked.Increment(ref abandoned)));
        }
        IDisposable AddAgent() => router.Register(new PipeRoutes([NoticeTypes.Agent])
        {
            Validate = NoticeProtocol.Validate, UnavailablePeers = new Dictionary<string, string> { [NoticeTypes.Notify] = "notices-off" }
        }, (message, _) =>
            Task.FromResult(new NoticePipeReply(NoticeProtocol.Reply(NoticeResults.Accepted, "session updated", message.EventId))));
        IDisposable AddNotices() => router.Register(new PipeRoutes([NoticeTypes.Notify, NoticeTypes.Remove, NoticeTypes.List, NoticeTypes.Status])
        {
            Validate = NoticeProtocol.Validate,
            Dependency = message => message.Wait == true ? new(NoticeTypes.Agent, "agent-off") : null
        }, Notify);
        async Task<NamedPipeClientStream> Connect()
        {
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await client.ConnectAsync(3000, token); return client; } catch { client.Dispose(); throw; }
        }
        async Task<NoticeMessage> Send(NamedPipeClientStream client, NoticeMessage message)
        {
            await NoticeFrames.WriteAsync(client, message, token);
            return await NoticeFrames.ReadMessageAsync(client, token) ?? throw new IOException("Missing reply");
        }
        void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS: " + label); count++;
        }
        using var hookInput = System.Text.Json.JsonDocument.Parse("""{"session_id":"fixture","hook_event_name":"PermissionRequest","tool_name":"Read","tool_input":{"file_path":"example.txt"}}""");
        var hook = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", hookInput.RootElement, chinese: false);
        var session = hook.Report ?? throw new Exception("Legacy hook did not build its report.");
        var ordinary = new NoticeMessage { Type = NoticeTypes.Notify, Title = "Test", EventId = "notice-event" };
        var ask = hook.Ask ?? throw new Exception("Legacy hook did not build its approval request.");

        var notices = AddNotices();
        var agents = AddAgent();
        using (var client = await Connect())
        {
            Check((await Send(client, ordinary)).EventId == "notice-event", "original notify frame and event ID use the shared pipe");
            Check((await Send(client, session)).Detail == "session updated", "original hook and notify frames share an existing connection");
            Check((await Send(client, new NoticeMessage { Type = NoticeTypes.Agent })).Detail == "bad-agent", "invalid hook frame is rejected before business handling");
            using (var waiting = await Connect())
            {
                Check((await Send(waiting, ask)).Waiting == true, "interactive hook gets its acceptance frame");
                agents.Dispose();
                var ended = await NoticeFrames.ReadMessageAsync(waiting, token);
                Check(ended is { Type: NoticeTypes.Result, Result: NoticeWaits.Dismissed, ActionKey: null } && abandoned == 1 && hook.Reply(ended) == null,
                    "disabling the agent dismisses a pending approval exactly once");
                action.TrySetResult(new NoticeMessage { Type = NoticeTypes.Result, Result = NoticeWaits.Action, ActionKey = "late" });
                Check(await NoticeFrames.ReadMessageAsync(waiting, token) == null, "late answer cannot become a second result");
            }
            Check((await Send(client, ordinary)).Result == NoticeResults.Accepted, "notifications remain available after the agent lease ends");
            Check((await Send(client, session)).Detail == "unknown-type" && (await Send(client, ask)).Detail == "agent-off",
                "absent agent rejects new reports and interactive requests");
            agents = AddAgent();
            notices.Dispose();
            Check((await Send(client, session)).Result == NoticeResults.Accepted, "old hook reports still work without the notices lease");
            Check((await Send(client, ordinary)).Detail == "notices-off", "missing notices service preserves CLI rejection semantics");
        }
        agents.Dispose();
        using (var other = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            bool gone = false;
            for (int i = 0; i < 15 && !gone; i++)
            {
                await Task.Delay(20, token);
                try { await other.ConnectAsync(100, token); break; } catch (TimeoutException) { gone = true; }
            }
            Check(gone, "no handler leaves no listening pipe");
        }
        using (AddNotices())
        {
            using var reopened = await Connect();
            Check((await Send(reopened, ordinary)).Result == NoticeResults.Accepted, "re-enabling acquires the same pipe name");
        }
        // A new package defines its own request and dependency names with no protocol switch in the host.
        var export = new PipeRoutes(["fixture.export"])
        {
            Dependency = _ => new("fixture.index", "index-off")
        };
        using (router.Register(export, Notify))
        {
            using var client = await Connect();
            var request = new NoticeMessage { Type = "fixture.export", EventId = "package-route" };
            Check((await Send(client, request)).Detail == "index-off", "a package can declare its own missing dependency reason");
            using (router.Register(new PipeRoutes(["fixture.index"]), Notify))
                Check((await Send(client, request)).Result == NoticeResults.Accepted, "a new message name routes through an independently registered dependency");
            Check((await Send(client, request)).Detail == "index-off", "retiring the dependency closes the dependent route on an open connection");
        }
        Console.WriteLine($"{count} shared listener checks passed.");
        return 0;
    }
}
