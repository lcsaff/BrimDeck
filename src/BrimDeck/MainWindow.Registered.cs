using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

public partial class MainWindow
{
    private const DeckPage RegisteredPage = (DeckPage)(-1);
    private static readonly Dictionary<string, DeckPage> LegacyPages = ContributionIds.Pages.ToDictionary(p => p.Value, p => p.Key);
    private static readonly HashSet<string> LegacyParts = ContributionIds.Parts.Values.ToHashSet();
    private readonly RegistrationViews.VisibilityScope _registrationVisibility = new();
    private readonly Dictionary<string, Button> _registeredButtons = [];
    private List<string> _overflowIds = [];
    private List<RegisteredContribution>? _registeredPages, _registeredParts;
    private string? _registeredPage;
    private (string Id, Guid Profile, int Theme, DeckSettings Settings)? _renderedRegistration;
    private Guid? _registrationProfile;
    private bool _registeredOpening;
    private Guid ActiveProfile => Profile ?? _app.Settings.CurrentProfile;
    private string CurrentPageId => _registeredPage ?? ContributionIds.Pages[CurrentPage];

    private List<RegisteredContribution> ExtraPages => _registeredPages ??= _app.Plugins?.Contributions.Where(c =>
        c.Contribution.Kind == ContributionKind.Page && !LegacyPages.ContainsKey(c.Contribution.Id)).ToList() ?? [];
    private List<RegisteredContribution> ExtraParts => _registeredParts ??= _app.Plugins?.Contributions.Where(c =>
        c.Contribution.Kind == ContributionKind.Compact && !LegacyParts.Contains(c.Contribution.Id)).ToList() ?? [];

    internal void InvalidateRegisteredViews()
    {
        _registeredPages = _registeredParts = null;
        _renderedRegistration = null;
        PluginPageContent.Content = null;
        if (!ExtraPages.Any(p => p.Contribution.Id == _registeredPage)) _registeredPage = null;
    }

    internal void RefreshPluginState()
    {
        // Native views handle their own data. Rebuild a registered presenter only when its published state changed.
        var next = _app.Plugins?.Contributions;
        if (next is null) return;
        bool Changed(List<RegisteredContribution> items) => items.Any(item =>
            !System.Text.Json.Nodes.JsonNode.DeepEquals(item.Contribution.State,
                next.FirstOrDefault(c => c.Contribution.Id == item.Contribution.Id)?.Contribution.State));
        bool page = Changed(ExtraPages), compact = Changed(ExtraParts);
        if (page) { _registeredPages = null; _renderedRegistration = null; if (_registeredPage is not null) RenderUsage(); }
        if (compact) { _registeredParts = null; RenderCompact(); }
    }

    private List<string> VisiblePageIds()
    {
        var known = DeckPages.Visible(Settings).Select(page => ContributionIds.Pages[page]);
        return RegistrationViews.Ordered(known, ExtraPages.Where(RegistrationShown).Select(c => c.Contribution.Id),
            Settings.ContributionLayout[nameof(Settings.PageOrder)]);
    }

    private bool RegistrationShown(RegisteredContribution c) => RegistrationViews.Shown(_app, Settings, ActiveProfile, c, EffectiveStyle);

    private string RegisteredTitle(string id) => LegacyPages.TryGetValue(id, out var page) ? PageTitle(page) :
        ExtraPages.FirstOrDefault(c => c.Contribution.Id == id) is { } entry ? RegistrationViews.Title(entry) : id;

    partial void OrderRegisteredButtons(List<Button> order)
    {
        foreach (var id in _registeredButtons.Keys.Where(id => ExtraPages.All(c => c.Contribution.Id != id)).ToList()) _registeredButtons.Remove(id);
        if (ExtraPages.Count == 0) return;
        var ids = RegistrationViews.Ordered(Settings.PageOrder.Select(p => ContributionIds.Pages[p]),
            ExtraPages.Select(c => c.Contribution.Id), Settings.ContributionLayout[nameof(Settings.PageOrder)]);
        order.Clear();
        foreach (var id in ids)
        {
            if (LegacyPages.TryGetValue(id, out var known)) { order.Add(PageButton(known)); continue; }
            if (!_registeredButtons.TryGetValue(id, out var button))
            {
                button = new Button { Style = AIUsageButton.Style };
                button.Click += (_, _) => SelectPageId(id);
                button.Content = new TextBlock { Text = "◆", FontSize = 10 };
                _registeredButtons.Add(id, button);
            }
            var name = RegisteredTitle(id);
            button.Height = _header.ButtonHeight;
            button.ToolTip = name; AutomationProperties.SetName(button, name);
            button.Foreground = UI.Brush(_registeredPage == id ? Look.Primary : Look.Secondary);
            order.Add(button);
        }
        order.Add(PageMoreButton);
    }

    partial void ResolveRegisteredButton(DeckPage page, ref Button button)
    {
        if (page == RegisteredPage && _registeredPage is { } id)
            button = !_overflowIds.Contains(id) && _registeredButtons.TryGetValue(id, out var own) ? own : PageMoreButton;
    }

    private void RestoreRegisteredPage()
    {
        if (_registrationProfile != ActiveProfile)
        {
            _registrationProfile = ActiveProfile;
            var saved = (string?)Settings.ContributionLayout[nameof(Settings.LastPage)];
            _registeredPage = ExtraPages.FirstOrDefault(p => p.Contribution.Id == saved && RegistrationShown(p))?.Contribution.Id;
        }
        if (_registeredPage is not null && !ExtraPages.Any(p => p.Contribution.Id == _registeredPage && RegistrationShown(p))) _registeredPage = null;
        if (_registeredPage is null && !Settings.PageOrder.Any(p => DeckPages.Shown(Settings, p)))
            _registeredPage = VisiblePageIds().FirstOrDefault();
    }

    private bool TryOpenConfiguredRegistration()
    {
        var target = (string?)Settings.ContributionLayout[nameof(Settings.DefaultPage)];
        if (target == "last" || string.IsNullOrEmpty(target))
            return _registeredPage is not null && Settings.DefaultPage == DefaultDeckPage.Last;
        if (!ExtraPages.Any(c => c.Contribution.Id == target && RegistrationShown(c))) return false;
        SelectPageId(target, false); return true;
    }

    private void SelectPageId(string id, bool remember = true)
    {
        if (LegacyPages.TryGetValue(id, out var page)) { SelectPage(page, remember); return; }
        if (!ExtraPages.Any(c => c.Contribution.Id == id && RegistrationShown(c))) return;
        if (CurrentPage == DeckPage.Agenda) LeaveAgenda();
        if (CurrentPage == DeckPage.Notices) { CloseNoticeForm(); ResetNoticeSearch(); }
        CloseSourceMenu(); _detailPopup?.Close(); _details = false; _handover.Drop();
        _registeredPage = id;
        if (remember)
        {
            Settings.LastPage = DeckPage.Usage;
            Settings.ContributionLayout[nameof(Settings.LastPage)] = id;
            _app.PanelSettingsEdited(this);
            foreach (var other in _app.Decks.ToList())
                if (other != this && ReferenceEquals(other.PanelSettings, PanelSettings)) other.SelectPageId(id, remember: false);
        }
        ApplySettings(false, pageOnly: true);
    }

    internal void OpenRegisteredPageAt(int place)
    {
        var ids = VisiblePageIds();
        if ((uint)place >= ids.Count) return;
        var id = ids[place];
        _app.PageOpenTiming?.Invoke("selection");
        if (IsOpenForHotkey)
        {
            if (CurrentPageId == id) CollapseFromHotkey(); else SelectPageId(id);
            return;
        }
        if (LegacyPages.TryGetValue(id, out var known)) { OpenFromHotkey(known); return; }
        _registeredOpening = true;
        try { OpenFromHotkey(); if (IsOpenForHotkey) SelectPageId(id); }
        finally { _registeredOpening = false; }
    }

    private bool RenderRegisteredPage()
    {
        if (_registeredPage is null || ExtraPages.FirstOrDefault(p => p.Contribution.Id == _registeredPage) is not { } item) return false;
        EmptyPanel.Visibility = ModelToolbar.Visibility = ApplicationPages.Visibility = Visibility.Collapsed;
        ShowPageContent(RegisteredPage);
        RefreshStatus();
        var key = (_registeredPage, ActiveProfile, Look.Generation, Settings);
        if (_renderedRegistration != key)
        {
            _renderedRegistration = key;
            var view = RegistrationViews.Create(_app, item, ActiveProfile, Look, cover: CoverColor);
            _registrationVisibility.Track(_app.Plugins, item, ActiveProfile, view);
            PluginPageContent.Content = view;
        }
        return true;
    }

    private sealed record RegisteredPart(string Id, FrameworkElement View, double Width, double Height);
    private List<RegisteredPart> CreateRegisteredParts(double scale)
    {
        var parts = new List<RegisteredPart>();
        foreach (var item in ExtraParts.Where(RegistrationShown))
        {
            var view = RegistrationViews.Create(_app, item, ActiveProfile, Look, scale, CoverColor);
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = view.DesiredSize;
            if (size.Width <= 0 || size.Height <= 0) continue;
            _registrationVisibility.Track(_app.Plugins, item, ActiveProfile, view);
            parts.Add(new(item.Contribution.Id, view, size.Width, size.Height));
        }
        return parts;
    }

    private (double Width, double Height) PageSize(DeckPage page)
    {
        if (page != RegisteredPage || _registeredPage is null) return DeckPages.Size(Settings, page);
        var layout = RegistrationViews.Layout(Settings, _registeredPage);
        return (Dimension("width", 640, DeckPages.MinWidth, DeckPages.MaxWidth), Dimension("height", 240, DeckPages.MinHeight, DeckPages.MaxHeight));
        double Dimension(string name, double fallback, double min, double max) =>
            layout?[name] is System.Text.Json.Nodes.JsonValue node && node.TryGetValue<double>(out var n) && double.IsFinite(n)
                ? Math.Clamp(n, min, max) : fallback;
    }

    private void SavePageSize(DeckPage page, double width, double height)
    {
        if (page != RegisteredPage || _registeredPage is null) { DeckPages.SetSize(Settings, page, width, height); return; }
        var layout = RegistrationViews.Layout(Settings, _registeredPage, create: true)!;
        layout["width"] = width;
        layout["height"] = height;
    }

    private List<string> CompactIds(IEnumerable<RegisteredPart> extra) => RegistrationViews.Ordered(
        Settings.CompactOrder(EffectiveStyle).Select(p => ContributionIds.Parts[p]), extra.Select(p => p.Id),
        Settings.ContributionLayout[EffectiveStyle == CompactStyle.Capsule ? nameof(Settings.CapsuleOrder) : nameof(Settings.NotchOrder)]);

    private static int CompactIndex(List<string> order, object part) => part switch
    {
        CompactPart known => order.IndexOf(ContributionIds.Parts[known]),
        RegisteredPart extra => order.IndexOf(extra.Id),
        _ => -1
    };
}
