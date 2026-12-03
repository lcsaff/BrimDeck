using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Agent;

public sealed partial class AgentPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IPluginImportNotes, IDesktopBinding, IAgentDesktop, IDesktopViewFactory, IDisposable
{
    public AgentMomentLook? NoticeLook(Notice notice, DeckSettings settings) => AgentShows.LookOf(notice, settings);
    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.AgentHarnessesFound = [.. (settings.AgentHarnessesFound ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        settings.AgentApprovalsHeld = [.. (settings.AgentApprovalsHeld ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        settings.AgentQuestionsHeld = [.. (settings.AgentQuestionsHeld ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        settings.AgentHarnessesSeen = [.. (settings.AgentHarnessesSeen ?? []).Where(id => id is { Length: > 0 }).Distinct(StringComparer.Ordinal)];
        settings.AgentStyles = BrimDeck.Core.Agents.AgentStyle.Normalize(settings.AgentStyles);
        // A tool keeps its choice only while that style exists and is not the default, which needs no entry.
        settings.AgentStyleOf = (settings.AgentStyleOf ?? []).Where(pair => pair.Key is { Length: > 0 } && pair.Value != BrimDeck.Core.Agents.AgentStyle.DefaultId && settings.AgentStyles.Any(style => style.Id == pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsAgents(style) && _compactAttention?.Invoke()?.IncludesAgents(settings, style) != true;

    internal const string CompactId = "brimdeck.agent.compact", SettingsId = "brimdeck.agent.settings", PipeId = "brimdeck.agent.pipe";
    private readonly AgentSessions _sessions = new();
    private readonly IntakeGate _intake = new(200, TimeSpan.FromSeconds(10));
    private readonly DispatcherTimer _age = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, TranscriptTail> _tails = new(StringComparer.Ordinal);
    private readonly HashSet<string> _starting = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private IPluginContext _context = null!;
    private AgentEnvironment? _environment;
    private Func<IDesktopNoticeSettingsData?>? _noticeSettings;
    private Func<IDesktopCompactAttention?>? _compactAttention;
    private AgentHistoryStore? _history;
    private bool _reading, _active, _dirty;
    public event Action? Changed;
    private TimeSpan Keep => TimeSpan.FromHours(Math.Max(1, _environment?.HistoryHours() ?? 24));

    public IEnumerable<ImportNote> AfterImport(BackupPackage package, DeckSettings settings)
    {
        var agents = MissingHooks(package.Settings.AgentHarnessesSeen);
        if (agents.Count > 0) yield return new(Loc.T("这些工具需要在“Agent”中开启：", "Turn these tools on in Agents:"), agents);
    }

    public PipeRoutes Routes { get; } = new([NoticeTypes.Agent])
    {
        Validate = NoticeProtocol.Validate,
        UnavailablePeers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [NoticeTypes.Notify] = "notices-off", [NoticeTypes.List] = "notices-off",
            [NoticeTypes.Remove] = "notices-off", [NoticeTypes.Status] = "notices-off"
        }
    };

    public void Attach(IDesktopPlatform desktop)
    {
        _iconDispatcher = desktop.Dispatcher; _iconDirectory = desktop.DataDirectory;
        _noticeSettings = () => desktop.Provider<IDesktopNoticeSettingsData>();
        _compactAttention = () => desktop.Provider<IDesktopCompactAttention>();
        Bind(new(desktop.DataDirectory, () => desktop.Settings.NoticeHistoryHours, () => desktop.Settings.NoticeHistory,
            notice =>
            {
                if (desktop.Provider<INoticesDesktop>() is not { Enabled: true } notices) return;
                foreach (var previous in notices.Hub.Notices.Where(item => item.AppKey == notice.AppKey && item.ReplaceKey == notice.ReplaceKey).ToArray())
                    notices.Delete(previous);
                notices.Post(notice);
            },
            key => desktop.Provider<INoticesDesktop>()?.CloseAsk(key)));
        _context.Own(desktop.RegisterPipe(Routes, HandleAsync));
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Settings && _environment is { } environment) Bind(environment);
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new(CompactId, ContributionKind.Compact, "Agent 会话", "Agent sessions"));
        context.Register(new(SettingsId, ContributionKind.Settings, "Agent", "Agent"));
        context.Register(new(PipeId, ContributionKind.Background, "会话上报", "Session reports"));
        _active = true;
        _age.Tick += (_, _) => { if (_sessions.Age(DateTimeOffset.UtcNow, Keep)) Updated(); UpdateTimers(); };
        _watch.Tick += async (_, _) => await ReadTranscriptsAsync();
        _save.Tick += (_, _) => Flush();
    }

    public void Bind(AgentEnvironment environment)
    {
        if (!_active) return;
        _environment = environment;
        _history ??= new AgentHistoryStore(environment.DataDirectory);
        _history.Configure(environment.KeepHistory(), Restore);
    }

    public AgentWait? PlanWait(NoticeMessage message, NoticeAppRule? rule, NoticeLevelStyles styles, int staySeconds)
    {
        if (!_active) return new(AgentWaitKind.Tell, TimeSpan.Zero);
        var settings = (_context.ReadSettings(null) as JsonObject)?.Deserialize<DeckSettings>() ?? new();
        settings.NoticeStyles = styles; settings.NoticeStaySeconds = staySeconds;
        return AgentShows.Wait(settings, message, rule);
    }

    public void Restore(IEnumerable<AgentSession> sessions)
    {
        if (!_active || !_sessions.Restore(sessions, DateTimeOffset.UtcNow, Keep)) return;
        Updated(); UpdateTimers();
    }

    private void Updated()
    {
        if (!_active) return;
        _dirty = true;
        if (!_save.IsEnabled && _environment?.KeepHistory() == true) _save.Start();
        _context.Publish(CompactId, new JsonObject { ["text"] = CompactText() });
        Changed?.Invoke();
    }

    private void Flush()
    {
        _save.Stop();
        if (_dirty && _history?.Save(All) == true) _dirty = false;
    }

    public IReadOnlyList<AgentSession> All => _sessions.All;
    public IReadOnlyList<AgentSession> Active => _sessions.Active(DateTimeOffset.UtcNow);

    private static bool Waits(AgentSession? session) => session?.State is AgentState.Approval or AgentState.Question;
    private static bool Busy(AgentSession? session) => session?.State is AgentState.Working or AgentState.Approval or AgentState.Question;

    public void Answered(string? replaceId)
    {
        if (_active && AgentKeys.Ask(replaceId) is var (harness, session) && _sessions.Answered(harness, session, DateTimeOffset.UtcNow)) Updated();
    }

    public async Task<NoticePipeReply> HandleAsync(NoticeMessage message, CancellationToken cancellation)
    {
        return await _age.Dispatcher.InvokeAsync(() =>
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_active || _context.Lifetime.IsCancellationRequested)
                return new NoticePipeReply(NoticeProtocol.Reply(NoticeResults.Rejected, "service-unavailable", message.EventId));
            if (message.Type != NoticeTypes.Agent || NoticeProtocol.Validate(message) is { })
                return new NoticePipeReply(NoticeProtocol.Reply(NoticeResults.Rejected, "bad-agent", message.EventId));
            return new NoticePipeReply(_intake.Admit(Environment.TickCount64) ? Report(message) : NoticeProtocol.Reply(NoticeResults.Rejected, "rate-limited", message.EventId));
        }, DispatcherPriority.Normal, cancellation);
    }

    private NoticeMessage Report(NoticeMessage message)
    {
        string harness = (message.AppId ?? "").Trim(), id = (message.Session ?? "").Trim();
        var before = _sessions.Find(harness, id);
        if (_sessions.Apply(message, DateTimeOffset.UtcNow)) Updated();
        var session = _sessions.Find(harness, id);
        if (id.Length > 0 && AgentSessions.Parse(message.State) is not null) Seen(harness);
        // A terminal can start long before its first instruction. Show the first prompt, then each new turn once.
        bool prompted = message.Title is { Length: > 0 } && session?.State == AgentState.Working
            && !(Busy(before) && before!.Prompt == session.Prompt);
        if (session is null) _starting.Remove(harness + "\u0001" + id);
        else if (before is null && session.State == AgentState.Started) _starting.Add(session.Key);
        else if (prompted || Busy(session) && _starting.Contains(session.Key))
            PresentPrompt(session, prompted ? session.Prompt : "", _starting.Remove(session.Key));
        else if (session.State == AgentState.Done) _starting.Remove(session.Key);
        // The session no longer waits for the user (it ran the tool, took a new prompt, finished, ended): the notice of its
        // approval or question leaves the island, and a hook that still waits for an answer here is let go.
        if (!Waits(session)) _environment?.CloseAsk(AgentKeys.For(harness, id));
        // A new prompt, or work after a rest: what the transcript said before is of an earlier turn.
        if (session is null) _tails.Remove(harness + "\u0001" + id);
        else if (message.Title is { Length: > 0 } && session.State == AgentState.Working || !Busy(before) || !_tails.ContainsKey(session.Key)) Follow(session);
        // The session's name in its tool: read when the session is first seen and after each turn, when the tool may have named
        // it (Claude names a session after its first prompt) or the user renamed it.
        if (session is not null && (before is null || session.State == AgentState.Done && before.State != AgentState.Done)) ReadTitle(session);
        // A turn whose prompt no hook told (it began before BrimDeck saw the session): its prompt is read from the transcript.
        if (session is { Turns.Count: > 0, Transcript: { Length: > 0 } } && session.Turns[^1].Prompt.Length == 0) ReadPrompt(session);
        UpdateTimers();
        return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
    }

    private void PresentPrompt(AgentSession session, string prompt, bool first)
    {
        var settings = Read(null).Deserialize<DeckSettings>() ?? new();
        if (settings.AgentStyleFor(session.Harness).Start.Show == AgentShow.None) return;
        string key = AgentKeys.Start(session.Harness, session.Id);
        _environment?.SessionStarted(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = NoticeKeys.Cli(null, session.Name),
            AppName = session.Name, InstanceKey = "cli::" + session.Name + ":" + key, ReplaceKey = key,
            IconRef = "agent:" + session.Harness, Title = first ? Loc.T("会话开始", "Session started") : Loc.T("开始处理指令", "Working on a prompt"), Body = prompt, Context = session.Project,
            Category = NoticeCategory.Info });
    }

    // The sessions whose name is being read.
    private readonly HashSet<string> _titling = new(StringComparer.Ordinal);

    private async void ReadTitle(AgentSession session)
    {
        if (!_titling.Add(session.Key)) return;
        try
        {
            var title = await Task.Run(() => AgentTitles.Read(session.Harness, session.Id, session.Transcript));
            if (_active && _sessions.Titled(session.Harness, session.Id, title)) Updated();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        finally { _titling.Remove(session.Key); }
    }

    // The turns whose prompt was looked for in the transcript, by the session's key and the turn's start: each is read once.
    private readonly HashSet<string> _promptRead = new(StringComparer.Ordinal);

    private async void ReadPrompt(AgentSession session)
    {
        if (!_promptRead.Add(session.Key + "\u0001" + session.Turns[^1].StartedAt.UtcTicks)) return;
        try
        {
            var prompt = await Task.Run(() => AgentTitles.LastPromptOf(session.Transcript));
            if (_active && _sessions.Prompted(session.Harness, session.Id, prompt)) Updated();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    // Takes a session off the notices page's list; its next report brings it back.
    public void Forget(AgentSession session)
    {
        if (!_sessions.Forget(session.Harness, session.Id)) return;
        _tails.Remove(session.Key);
        UpdateTimers();
        Updated();
    }

    // A tool of the catalog that reports a session is connected: the settings remember it (DeckSettings.AgentHarnessesSeen) until
    // its hooks are installed again, updated or removed. Saved once per tool, not with every report.
    private void Seen(string harness)
    {
        if (AgentHarnesses.Find(harness) is null || !_seen.Add(harness)) return;
        var globals = _context.ReadSettings(null) as JsonObject ?? new();
        var seen = globals["AgentHarnessesSeen"]?.Deserialize<List<string>>() ?? [];
        if (seen.Contains(harness)) return;
        seen.Add(harness);
        globals["AgentHarnessesSeen"] = JsonSerializer.SerializeToNode(seen);
        _context.WriteSettings(null, globals);
    }

    // Starts reading the session's transcript from its end. Only a file on a local drive is read: a path inside a WSL
    // distribution is none of Windows', and a network path is never opened on a sender's word.
    private void Follow(AgentSession session)
    {
        _tails.Remove(session.Key);
        if (session.Transcript is not { Length: > 3 } file || !char.IsAsciiLetter(file[0]) || file[1] != ':' || file[2] is not ('\\' or '/')) return;
        long length = AgentTranscripts.Length(file);
        if (length >= 0) _tails[session.Key] = new TranscriptTail(file, length);
    }

    private async Task ReadTranscriptsAsync()
    {
        if (!_active || _reading) return;
        _reading = true;
        try
        {
            var reads = _sessions.All.Where(Busy).Select(session => (Session: session, Tail: _tails.GetValueOrDefault(session.Key))).Where(read => read.Tail is not null).ToList();
            if (reads.Count == 0) return;
            var stopped = await Task.Run(() => reads.Where(read => Stopped(read.Tail!)).ToList());
            if (!_active) return;
            bool changed = false;
            foreach (var (session, tail) in stopped)
            {
                // Read anew since (a new prompt came meanwhile): what was read is of the turn before.
                if (!ReferenceEquals(_tails.GetValueOrDefault(session.Key), tail) || !_sessions.Interrupted(session.Harness, session.Id, DateTimeOffset.UtcNow)) continue;
                _environment?.CloseAsk(AgentKeys.For(session.Harness, session.Id));
                changed = true;
            }
            if (changed) Updated();
        }
        finally { _reading = false; UpdateTimers(); }
    }

    // Whether what was added to the transcript says that the user stopped the turn.
    private static bool Stopped(TranscriptTail tail)
    {
        bool stopped = false;
        foreach (var line in tail.Read())
        {
            if (!line.Contains(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) continue;
            using var record = AgentTranscripts.Record(line);
            stopped |= record is not null && AgentTranscripts.Interrupted(record.RootElement);
        }
        return stopped;
    }

    // The timers run only while there is a session to age, and one whose transcript is read.
    private void UpdateTimers()
    {
        if (!_active) return;
        var all = _sessions.All;
        if (all.Count > 0 && !_age.IsEnabled) _age.Start(); else if (all.Count == 0) _age.Stop();
        foreach (var key in _tails.Keys.Where(key => all.All(session => session.Key != key)).ToList()) _tails.Remove(key);
        _starting.RemoveWhere(key => all.All(session => session.Key != key));
        bool watch = all.Any(session => Busy(session) && _tails.ContainsKey(session.Key));
        if (watch && !_watch.IsEnabled) _watch.Start(); else if (!watch) _watch.Stop();
    }


    public void Clear()
    {
        if (!_active) return;
        _sessions.Clear(); _tails.Clear(); _starting.Clear(); UpdateTimers(); Updated(); Flush();
    }

    public void Dispose()
    {
        _icons?.Dispose(); _icons = null; _noticeSettings = null;
        if (!_active) return;
        _active = false;
        _age.Stop(); _watch.Stop(); Flush();
        _tails.Clear(); _starting.Clear();
        _environment = null;
        Changed = null;
    }
}
