using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

// This package is built only for the independent-business acceptance run.
public sealed class Counter : IOfficialPlugin, IDesktopViewFactory, IDesktopSettingsPlacement, IDesktopSettingsPages, IPluginViews, IPluginCommands
{
    private IPluginContext _context = null!;
    private long _ticks;
    private string? _publishedLabel;
    private readonly HashSet<(string Id, string Window)> _visible = [];

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new("counter.page", ContributionKind.Page, "Counter page", State: new JsonObject { ["text"] = "Counter page data" }));
        context.Register(new("counter.compact", ContributionKind.Compact, "Counter compact", State: new JsonObject { ["text"] = "Counter badge" }));
        context.Register(new("counter.indicator", ContributionKind.Indicator, "Counter indicator"));
        context.Register(new("counter.settings", ContributionKind.Settings, "Counter settings"));
        context.Register(new("counter.inspect", ContributionKind.Command, "Inspect counter"));
        context.Register(new PluginContribution("counter.hotkey", ContributionKind.Hotkey, "Counter shortcut") { Gesture = "Ctrl+Alt+Shift+F11" });
        context.Register(new("counter.worker", ContributionKind.Background, "Count time"));
        context.Own(new Timer(_ => Interlocked.Increment(ref _ticks), null, 0, 50));
    }

    public FrameworkElement? CreateView(string id, DesktopViewRequest request)
    {
        if (id == "counter.indicator")
        {
            var marker = new Border { Background = System.Windows.Media.Brushes.LimeGreen };
            AutomationProperties.SetAutomationId(marker, id);
            return marker;
        }
        if (id != "counter.settings") return null;
        if (request.Group == "details")
        {
            var editor = new TextBox();
            AutomationProperties.SetAutomationId(editor, "counter.details.editor");
            return editor;
        }
        var button = new Button { Content = _publishedLabel ?? request.Options["label"]?.GetValue<string>() ?? "Save counter label" };
        AutomationProperties.SetAutomationId(button, "counter.save");
        button.Click += (_, _) => _context.WriteSettings(request.ProfileId, new JsonObject { ["label"] = "Saved counter label" });
        return button;
    }

    public void PublishLabel(string label)
    {
        _publishedLabel = label;
        _context.Publish("counter.settings", new JsonObject { ["label"] = label });
    }

    public IReadOnlyList<DesktopSettingsPlacement> SettingsPlacements(string contributionId) =>
        contributionId == "counter.settings" ? [new("settings.appearance", "notch", 20)] : [];

    public IReadOnlyList<DesktopSettingsPage> SettingsPages(string contributionId) =>
        contributionId == "counter.settings" ?
        [
            new("counter.settings", "计数器设置", "Counter settings", "page", []),
            new("counter.settings.details", "计数器详情", "Counter details", "details", [], ShowInNavigation: false)
        ] : [];

    public void VisibilityChanged(PluginView view)
    {
        var key = (view.ContributionId, view.WindowId);
        if (view.Visible) _visible.Add(key); else _visible.Remove(key);
    }

    public ValueTask<PluginCommandResult> ExecuteAsync(string id, JsonNode? arguments, CancellationToken cancellation) =>
        ValueTask.FromResult(new PluginCommandResult(true, Value: new JsonObject
        {
            ["ticks"] = Interlocked.Read(ref _ticks), ["pageVisible"] = _visible.Any(p => p.Id == "counter.page"),
            ["compactVisible"] = _visible.Any(p => p.Id == "counter.compact"), ["settingsVisible"] = _visible.Any(p => p.Id == "counter.settings")
        }));
}
