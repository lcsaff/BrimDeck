using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using JsonValue = System.Text.Json.Nodes.JsonValue;
using Path = System.IO.Path;

namespace BrimDeck.Usage;

public sealed partial class UsagePlugin : IOfficialPlugin, IThemePreferencesProvider, IDesktopSettingsValidator, ICompactVisibility, IPluginImportNotes, IDesktopBinding, IPluginBackupCollections, IDesktopViewFactory, IDesktopSettingsPages, IDesktopSettingsReset, IDesktopToolbarContent, IPluginCommands, IAsyncDisposable
{
    IThemePreferences IThemePreferencesProvider.ThemePreferences { get; } = new UsageThemePreferences();

    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        var seen = new HashSet<Guid>();
        settings.Apps = settings.Apps.Where(app => app is not null && ProviderCatalog.Sources.Contains(app.QuotaSource)).ToList();
        int shown = 0;
        foreach (var app in settings.Apps)
        {
            // Rows switched on past the limit are kept with their settings but switched off.
            if (app.Enabled && ++shown > AppPresets.MaximumShownApps) app.Enabled = false;
            if (app.InstanceId == Guid.Empty || !seen.Add(app.InstanceId))
            {
                do { app.InstanceId = Guid.NewGuid(); } while (!seen.Add(app.InstanceId));
            }
            app.Normalize();
        }
        settings.Width = double.IsFinite(settings.Width) ? Math.Clamp(settings.Width, DeckPages.MinWidth, DeckPages.MaxWidth) : 760;
        settings.Width = Math.Max(settings.Width, settings.MinimumWidth);
        settings.Height = double.IsFinite(settings.Height) ? Math.Clamp(settings.Height, DeckPages.MinHeight, DeckPages.MaxHeight) : 240;
        if (settings.QuickSize is { } quick && !Enum.IsDefined(quick)) settings.QuickSize = null;
        settings.SetHotkey(HotkeyKind.Refresh, settings.RefreshHotkey);
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsSummary(style);

    private IPluginContext _context = null!;
    private UsageEnvironment? _environment;
    private IDesktopPlatform? _desktop;
    private bool _hasReadCompleted;
    private bool _syncAsked;
    private UsageAccountSources? _accounts;
    private DispatcherTimer? _timer;
    private BackgroundPrices? _priceRefresh;
    private Task<List<ProviderSnapshot>>? _running;
    private IReadOnlyList<ProviderSnapshot> _latest = [];
    private readonly QuotaLevels _quotaLevels = new();
    private event Action? Changed;
    public IUsageReader Reader { get; private set; } = null!;
    public UsageLastSeen LastSeen { get; private set; } = null!;
    public Pricing Prices { get; private set; } = null!;
    public CancellationToken Lifetime { get; private set; }
    public DateTime CycleStarted { get; private set; } = DateTime.UtcNow;

    public IEnumerable<ImportNote> AfterImport(BackupPackage package, DeckSettings settings)
    {
        var signIns = MissingSignIns(settings);
        var keys = ConfigBackup.KeysToEnter(package, settings).Select(row => settings.Entry(row.InstanceId)?.Name ?? row.Name).Distinct().ToList();
        if (signIns.Count > 0) yield return new(Loc.T("这些来源需要在“配额与统计”中重新登录：", "Sign in again in Quotas and usage for:"), signIns);
        if (keys.Count > 0) yield return new(Loc.T("这些来源需要在“配额与统计”中重新填写 API 密钥：", "Enter the API key again in Quotas and usage for:"), keys);
    }

    public void Attach(IDesktopPlatform desktop)
    {
        _desktop=desktop;
        bool Wanted() => desktop.VisibleSettings.Any(settings => settings.QuotaWanted);
        DeckSettings DataSettings()
        {
            var settings = desktop.Settings.Copy();
            if (!settings.QuotaWanted && Wanted()) settings.UsagePage = true;
            return settings;
        }
        Bind(new(desktop.DataDirectory, desktop.Dispatcher, desktop.Credentials, DataSettings,
            () => !desktop.Exiting && !desktop.Offline && desktop.Settings.UsageAutoSync && Wanted(), desktop.Post));
    }

    void IDesktopBinding.Changed(DesktopChange change) => UpdateSchedule();

    public JsonArray ExportRows(string entry) => entry == "prices.json"
        ? System.Text.Json.JsonSerializer.SerializeToNode(Prices.ManualModels)!.AsArray()
        : throw new ArgumentException("Unknown usage backup collection.", nameof(entry));

    public void ImportRows(string entry, JsonArray rows)
    {
        if (entry != "prices.json") throw new ArgumentException("Unknown usage backup collection.", nameof(entry));
        if (Prices.MergeManual(System.Text.Json.JsonSerializer.Deserialize<List<ModelPrice>>(rows) ?? []) < 0)
            throw new System.IO.IOException(Loc.T("无法写入手动模型价格。", "Could not write manual model prices."));
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        Lifetime = context.Lifetime;
        context.Register(new("brimdeck.usage.page", ContributionKind.Page, "AI 用量", "AI usage"));
        context.Register(new("brimdeck.usage.compact", ContributionKind.Compact, "配额环", "Quota rings"));
        context.Register(new("brimdeck.usage.settings", ContributionKind.Settings, "用量同步", "Usage synchronization"));
        context.Register(new("brimdeck.usage.prices", ContributionKind.Settings, "模型价格", "Model prices"));
        context.Register(new("brimdeck.usage.refresh", ContributionKind.Command, "刷新用量", "Refresh usage"));
        context.Register(new("brimdeck.usage.refresh-key", ContributionKind.Hotkey, "同步用量", "Sync usage") { GestureSetting = nameof(DeckSettings.RefreshHotkey) });
        context.Register(new("brimdeck.usage.sync", ContributionKind.Background, "用量采集", "Usage collection"));
    }

    public void Bind(UsageEnvironment environment)
    {
        if (_environment is not null) { UpdateSchedule(); return; }
        _environment = environment;
        string folder = environment.DataDirectory;
        _accounts = new UsageAccountSources(folder, work => _context.Track(work));
        Reader = new UsageService(_accounts, secrets: environment.Secrets,
            quotaCache: Path.Combine(folder, ClaudeQuotaCache.FileName), kimiQuotaCache: Path.Combine(folder, KimiQuotaCache.FileName),
            cursorPriceCache: Path.Combine(folder, CursorPrices.FileName));
        Prices = new Pricing(folder);
        LastSeen = new UsageLastSeen(Path.Combine(folder, UsageLastSeen.FileName));
        _latest = LastSeen.Load(environment.Settings());
        Reader.RestoreLastReadings(_latest);
        _priceRefresh = new BackgroundPrices(token => Prices.RefreshAsync(cancellation: token),
            () => environment.Dispatcher.InvokeAsync(() => { if (!Lifetime.IsCancellationRequested) Changed?.Invoke(); }));
        Reader.BackgroundReadFinished += BackgroundReadFinished;
        _timer = new DispatcherTimer(DispatcherPriority.Background, environment.Dispatcher) { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += Tick;
        UpdateSchedule();
        if (environment.AutoSync()) _ = BackgroundRefresh(false);
    }

    public IReadOnlyList<string> MissingSignIns(DeckSettings prepared)
    {
        var signIns = new List<string>();
        foreach (var edition in new[] { WorkBuddyUsage.China, WorkBuddyUsage.International })
            if (prepared.Apps.Any(a => a.Enabled && a.QuotaSource == edition.Id) && !AccountConnected(edition.Id))
                signIns.Add(ProviderCatalog.Name(edition.Id));
        if (prepared.Apps.Any(a => a.Enabled && a.QuotaSource == ProviderId.MiMo) && !AccountConnected(ProviderId.MiMo))
            signIns.Add(ProviderCatalog.Name(ProviderId.MiMo));
        return signIns;
    }

    public bool AccountConnected(ProviderId id) => _accounts is { } accounts && id switch
    {
        ProviderId.MiMo or ProviderId.MiMoLinked => accounts.MiMo.SignedIn,
        ProviderId.Doubao or ProviderId.Dola => accounts.Doubao.SignedIn(id),
        ProviderId.WorkBuddy or ProviderId.WorkBuddyAi => Reader.WorkBuddyConnected(id),
        ProviderId.Qianwen or ProviderId.QwenCloud => Reader.QianwenConnected(id),
        ProviderId.VolcengineArk or ProviderId.BytePlusArk => Reader.VolcengineConnected(id),
        _ => false
    };

    public void UpdateSchedule()
    {
        if (_timer is null) return;
        if (!Lifetime.IsCancellationRequested && _environment!.AutoSync())
        {
            if (!_timer.IsEnabled) { CycleStarted = DateTime.UtcNow; _timer.Start(); }
        }
        else _timer.Stop();
    }

    private async void Tick(object? sender, EventArgs e) => await BackgroundRefresh(false);
    private async Task BackgroundRefresh(bool completion)
    {
        try { await Request(false, completion); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Trace.WriteLine(ex); }
    }
    private void BackgroundReadFinished(bool first)
    {
        _environment?.Dispatcher.InvokeAsync(async () =>
        {
            if (!Lifetime.IsCancellationRequested && (first || _environment.AutoSync())) await BackgroundRefresh(true);
        });
    }

    private async Task Request(bool manual, bool completion)
    {
        if (_environment is not { } env || Lifetime.IsCancellationRequested) return;
        try
        {
            var settings = env.Settings();
            if (manual) settings.UsagePage = true;
            var readings = await CollectAsync(settings, null, null, completion);
            if (!Lifetime.IsCancellationRequested) LastSeen.Save(readings, settings);
        }
        catch (OperationCanceledException) when (Lifetime.IsCancellationRequested) { }
    }

    public Task<List<ProviderSnapshot>> CollectAsync(DeckSettings settings, DateTime? start,
        Action<IReadOnlyList<ProviderSnapshot>>? progress, bool backgroundCompletion)
    {
        Lifetime.ThrowIfCancellationRequested();
        if (_environment is { } env && !env.Dispatcher.CheckAccess())
            return env.Dispatcher.InvokeAsync(() => CollectAsync(settings, start, progress, backgroundCompletion)).Task.Unwrap();
        if (_running is { IsCompleted: false }) return _running;
        _timer?.Stop();
        _running = Collect();
        _context.Track(_running);
        return _running;

        async Task<List<ProviderSnapshot>> Collect()
        {
            try
            {
                if (settings.EnabledApps.Any()) _priceRefresh?.Start(Lifetime);
                var result = await Task.Run(() => Reader.RefreshAsync(settings, Lifetime, start, progress, backgroundCompletion), Lifetime);
                Lifetime.ThrowIfCancellationRequested();
                _latest = result;
                _hasReadCompleted=true;
                if (_quotaLevels.Update(settings, result) is { } rise && settings.QuotaAlerts) PostQuotaNotice(rise, settings);
                Changed?.Invoke();
                return result;
            }
            finally
            {
                _hasReadCompleted=true;
                UpdateSchedule();
                // The task's completed state becomes visible after this continuation returns.
                // Refresh the retained toolbar then, so detail-mode arrows stop spinning too.
                if(_environment is {} current)
                    _ = current.Dispatcher.InvokeAsync(()=> {if(!Lifetime.IsCancellationRequested)Changed?.Invoke();},DispatcherPriority.Background);
            }
        }
    }

    private void PostQuotaNotice(QuotaLevels.Rise rise, DeckSettings settings)
    {
        string label=UI.QuotaLabel(new Quota(rise.Metric.Label,0,null,rise.Metric.Window));
        _environment?.PostNotice(UsageQuotaNotices.Input(rise,label,settings));
    }

    public async ValueTask<PluginCommandResult> ExecuteAsync(string contributionId, JsonNode? arguments, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_environment is { } env && !env.Dispatcher.CheckAccess())
            await env.Dispatcher.InvokeAsync(() => Request(true, false)).Task.Unwrap();
        else await Request(true, false);
        return new(true);
    }

    public FrameworkElement? CreateView(string id, DesktopViewRequest request)
    {
        if(id=="brimdeck.usage.page")
        {
            if(request.RelatedView is UsagePage related)
                return request.Group switch {"toolbar.replacement"=>related.ReplacementToolbar,"toolbar.right"=>related.RightToolbar,"toolbar.leading"=>related.ApplicationPages,_=>null};
            if(request.Group.StartsWith("toolbar.",StringComparison.Ordinal))return null;
            if(_environment is not {} environment)return null;
            var page=new UsagePage(request,()=>_desktop?.Profile(request.ProfileId)??environment.Settings(),()=>_latest,Prices,
                async start=> {var settings=environment.Settings();settings.UsagePage=true;_syncAsked=true;
                    try{var task=CollectAsync(settings,start,null,false);Changed?.Invoke();var readings=await task;if(!Lifetime.IsCancellationRequested)LastSeen.Save(readings,settings);}
                    finally{_syncAsked=false;Changed?.Invoke();}},
                ()=>_running is {IsCompleted:false},()=>_hasReadCompleted,()=>Lifetime.IsCancellationRequested,
                ()=>_desktop?.OpenSettings("legacy:3",null),()=>_desktop?.CollapsePanel(request.ProfileId),
                ()=>environment.AutoSync(),()=>CycleStarted,()=>_syncAsked,value=>SetOption(nameof(DeckSettings.UsageAutoSync),value));
            page.Loaded+=(_,_)=>Changed+=page.RenderUsage;
            page.Unloaded+=(_,_)=>Changed-=page.RenderUsage;
            return page;
        }
        if (id == "brimdeck.usage.settings" && request.Group != "prices" && request.Controls is { } controls && _environment is { } env)
        {
            return SettingsView(env, request, controls);
        }
        if ((id == "brimdeck.usage.prices" || id == "brimdeck.usage.settings" && request.Group == "prices")
            && request.Controls is { } priceControls && _environment is not null)
            return PriceSettingsView(priceControls, request);
        if(id!="brimdeck.usage.compact")return null;
        var panel=new UsageCompactPanel(request.Scale) {Orientation=Orientation.Horizontal};
        var readings=new StackPanel {Orientation=Orientation.Horizontal};panel.Children.Add(readings);panel.Source=readings;
        void Render()
        {
            readings.Children.Clear();
            if(_environment is not {} environment)return;
            var settings=environment.Settings();
            foreach(var column in DashboardUsage.Columns(settings,_latest))readings.Children.Add(CompactRing(column,request,settings));
        }
        panel.Loaded+=(_,_)=> {Changed+=Render;Render();};
        panel.Unloaded+=(_,_)=>Changed-=Render;
        Render();return panel;
    }

    public bool HasToolbarContent(string contributionId,string slot)=>contributionId=="brimdeck.usage.page"&&slot is "replacement" or "right" or "leading";

    private static FrameworkElement CompactRing(DashboardColumn column, DesktopViewRequest request, DeckSettings settings)
    {
        bool Option(string name, bool fallback) => request.Options[name] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;
        var style = settings.QuotaRingStyle;
        if (request.Options[nameof(DeckSettings.QuotaRingStyle)] is JsonValue choice && choice.TryGetValue<int>(out var selected)
            && Enum.IsDefined((QuotaRingStyle)selected)) style = (QuotaRingStyle)selected;
        var ring = QuotaRing.For(column.Quota, column.Entry, style, Option(nameof(DeckSettings.QuotaRingRemaining), settings.QuotaRingRemaining));
        double rowScale = CompactGeometry.SafeScale(request.Scale);
        var diameter = style == QuotaRingStyle.Nested ? Math.Max(CompactGeometry.MinimumRingDiameter, CompactGeometry.Whole(16 * rowScale)) : Math.Max(1, CompactGeometry.Whole(QuotaRing.Single * rowScale));
        double ringScale = style == QuotaRingStyle.Nested ? diameter / CompactGeometry.DefaultRingDiameter : rowScale;
        double thickness = Math.Max(.5, CompactGeometry.Half((ring.Shares.Count >= 3 ? 1.5 : 2) * ringScale));
        double innerGap = Math.Max(.5, CompactGeometry.Half((ring.Shares.Count >= 3 ? 1 : 2) * ringScale));
        var dial = new Grid { Width = diameter, Height = diameter,
            ToolTip = $"{column.Entry.Name} · {ring.Detail}", VerticalAlignment = VerticalAlignment.Center };
        var theme = ThemeColor.TryParse(column.Entry.ThemeColor, out var own) ? own : request.Palette.AppColor(column.Entry.QuotaSource);
        var color = request.HighContrast ? SystemColors.WindowTextColor : request.Readable(Color.FromArgb(theme.A, theme.R, theme.G, theme.B), 2);
        var stroke = new SolidColorBrush(color);
        var trackColor = request.Palette["ringTrack"];
        var track = new SolidColorBrush(Color.FromArgb(trackColor.A, trackColor.R, trackColor.G, trackColor.B));
        double center = diameter / 2;
        for (int i = 0; i < ring.Shares.Count; i++)
        {
            double share = ring.Shares[i] ?? 0;
            if (double.IsNaN(share)) continue;
            double radius = Math.Max(.5, center - thickness / 2 - i * (thickness + innerGap));
            dial.Children.Add(new System.Windows.Shapes.Path { Stroke = track, StrokeThickness = thickness,
                Data = new EllipseGeometry(new Point(center, center), radius, radius) });
            if (share <= 0) continue;
            double sweep = share * Math.PI / 50;
            var figure = new PathFigure(new Point(center, center - radius),
                [new ArcSegment(new Point(center + radius * Math.Sin(sweep), center - radius * Math.Cos(sweep)),
                    new Size(radius, radius), 0, share > 50, SweepDirection.Clockwise, true)], false);
            Geometry progress = share >= 100 ? new EllipseGeometry(new Point(center, center), radius, radius) : new PathGeometry([figure]);
            dial.Children.Add(new System.Windows.Shapes.Path { Stroke = stroke, StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Data = progress });
        }
        if (Option(nameof(DeckSettings.QuotaRingLetters), settings.QuotaRingLetters))
            dial.Children.Add(new TextBlock { Text = CompactGeometry.RingLetterFor(true, column.Entry.Name), FontFamily = request.PanelFont,
                FontSize = CompactGeometry.Half(7 * ringScale), Foreground = stroke, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (column.Quota.LastSeenAt is not null) dial.Opacity = UsageLastSeen.Dimmed;
        return dial;
    }

    public async ValueTask DisposeAsync()
    {
        if (_timer is not null) { _timer.Stop(); _timer.Tick -= Tick; }
        if (Reader is null) return;
        Reader.BackgroundReadFinished -= BackgroundReadFinished;
        Changed = null;
        // RefreshAsync releases its semaphore in finally. Dispose it after cancellation has unwound the read.
        try { await Task.WhenAll(_running ?? Task.CompletedTask, _priceRefresh?.Running ?? Task.CompletedTask).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
        try
        {
            if (Reader is UsageService service) await service.WaitForBackgroundReadsAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
        finally
        {
            Reader.Dispose();
            Prices?.Dispose();
            _environment = null;
            _accounts = null;
            _signInCancellations.Clear();
        }
    }
}
