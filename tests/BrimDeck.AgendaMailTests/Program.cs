using BrimDeck.Agenda;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Mail;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;

internal static class Program
{
    private static int _checks;
    private static void Check(bool passed, string name)
    {
        if (!passed) throw new InvalidOperationException(name);
        Console.WriteLine(name);
        _checks++;
    }

    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.InvokeAsync(async () =>
        {
            var scratch = Directory.CreateTempSubdirectory("BrimDeck-agenda-mail-");
            try
            {
                await Agenda(scratch.FullName);
                await AgendaSettingsChecks.Run(scratch.FullName);
                await NoticeAgendaChecks.Run(scratch.FullName);
                await Mail();
                Console.WriteLine($"{_checks} checks passed");
                app.Shutdown();
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
            finally { scratch.Delete(recursive: true); }
        });
        return app.Run();
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }

    private static async Task Agenda(string directory)
    {
        var settings = new DeckSettings();
        bool enabled = false;
        var notices = new List<NoticeInput>();
        var environment = new AgendaEnvironment(directory, Dispatcher.CurrentDispatcher, () => settings,
            () => enabled, notices.Add, _ => { });
        var clock = new DateTime(2026, 12, 2, 9, 0, 0);
        var day = DateOnly.FromDateTime(clock);
        using (var plugin = new AgendaPlugin())
        {
            var agenda = plugin.Bind(environment);
            agenda.Clock = () => clock;
            await Until(() => agenda.ReadState.HasValue);
            Check(ReferenceEquals(agenda, plugin.Bind(environment)), "Windows share one planner book");
            Check(!agenda.CanNotify && agenda.Book.SetNote(day, "Offline note"), "Planner remains editable with notifications disabled");
            var item = agenda.Book.AddEvent("Meeting", clock.AddMinutes(16), null, false, clock, remind: 15);
            Check(item != null, "An event retains its reminder without the notification plugin");
            enabled = true;
            clock = clock.AddMinutes(1);
            agenda.Book.SetNote(day, "Saved note");
            Check(notices.Single().Title == "Meeting", "A hidden planner delivers a due reminder");
            enabled = false;
            agenda.Book.AddEvent("Quiet event", clock.AddMinutes(16), null, false, clock, remind: 15);
            clock = clock.AddMinutes(1);
            agenda.Book.SetNote(day, "Edited while quiet");
            Check(notices.Count == 1, "Disabled notifications do not receive late reminders");
        }
        using var next = new AgendaPlugin();
        var restored = next.Bind(environment);
        await Until(() => restored.ReadState.HasValue);
        Check(restored.Book.Note(day) == "Edited while quiet" && restored.Book.Events.Count == 2,
            "Plugin disposal flushes the original agenda.json before a new activation");
    }

    private static async Task Mail()
    {
        var account = new MailAccount { Address = "fixture@example.invalid", Host = "localhost", Provider = MailProviders.Custom };
        int reads = 0;
        bool enabled = false;
        var environment = new MailEnvironment(Dispatcher.CurrentDispatcher, () => [account], () => enabled,
            _ => throw new InvalidOperationException("Unexpected mail notification"),
            _ => { Interlocked.Increment(ref reads); return ""; },
            (_, _) => throw new InvalidOperationException("Unexpected token rotation"), error => throw error);
        const string id = "brimdeck.mail", contribution = "brimdeck.mail.background";
        await using var runtime = new PluginRuntime(new Version(1, 4, 0), new NoSettings());
        await runtime.LoadAsync([new(new PluginManifest(id, "1.0.0", "1.4.0", "1.4.0", "BrimDeck.Mail.dll",
            typeof(MailPlugin).FullName!, [contribution, "brimdeck.mail.settings"], []), () => new MailPlugin())]);
        var plugin = runtime.GetProvider<IMailDesktop>(contribution)!;
        var mail = plugin.Bind(environment);
        await Until(() => mail.Status(account.Id)?.State == MailState.Refused);
        Check(!mail.CanNotify && reads == 1, "A mailbox still checks its credential while notifications are unavailable");
        Check(ReferenceEquals(mail, plugin.Bind(environment)), "Rebinding does not create another mail connection");
        mail.Retry(account.Id);
        await Until(() => reads >= 2 && mail.Status(account.Id)?.State == MailState.Refused);
        enabled = true;
        mail.ApplySettings();
        Check(mail.CanNotify && reads == 2, "Notification availability changes without replacing the mailbox identity");
        await runtime.SetEnabledAsync(id, false);
        int stopped = reads;
        mail.Retry(account.Id);
        await Task.Delay(100);
        Check(mail.Status(account.Id) == null && reads == stopped, "Disabling mail closes its watcher and ignores late callbacks");
    }

    private sealed class NoSettings : IPluginSettingsStore
    {
        public JsonNode? Read(string pluginId, string? profileId) => null;
        public void Write(string pluginId, string? profileId, JsonNode? value) { }
    }
}
