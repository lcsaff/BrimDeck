using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private const int RegisteredSettingsPage = int.MaxValue;
    private string? _registeredSettingsId;
    private readonly RegistrationViews.VisibilityScope _settingsVisibility = new();
    private System.Text.Json.Nodes.JsonNode? _settingsContributionState;

    private bool SettingsPageAvailable(int page) => page switch
    {
        3 or 4 => _app.HasContribution("brimdeck.usage.page"),
        5 or 6 or MusicGesturesPage => _app.HasContribution("brimdeck.music.settings"),
        AgentsSettingsPage => _app.HasContribution("brimdeck.agent.compact"),
        ClipboardSyncSettingsPage => _app.HasContribution("brimdeck.sync.settings"),
        ShelfLayoutSettingsPage or ClipboardSettingsPage or TransferSettingsPage => _app.HasContribution("brimdeck.shelf.settings"),
        MailSettingsPage => _app.HasContribution("brimdeck.mail.settings"),
        AgendaSettingsPage => _app.HasContribution("brimdeck.agenda.settings"),
        WeatherSettingsPage => _app.HasContribution("brimdeck.weather.settings"),
        NoticesSettingsPage or NoticeAppsSettingsPage => _app.HasContribution("brimdeck.notices.settings"),
        _ => true
    };

    private IEnumerable<RegisteredContribution> RegisteredSettings() => _app.Plugins?.Contributions.Where(c =>
        c.Contribution.Kind == ContributionKind.Settings && c.Contribution.Id is not (ClockViews.SettingsId or "brimdeck.sync.settings" or "brimdeck.shelf.settings" or "brimdeck.music.settings" or "brimdeck.agent.settings" or "brimdeck.agenda.settings" or "brimdeck.weather.settings" or "brimdeck.notices.settings")) ?? [];

    private void AddRegisteredNavigation()
    {
        foreach (var item in RegisteredSettings())
        {
            string id = item.Contribution.Id, name = RegistrationViews.Title(item);
            bool selected = _page == RegisteredSettingsPage && _registeredSettingsId == id;
            if (selected) _settingsContributionState = item.Contribution.State?.DeepClone();
            var button = new Button { Style = (Style)FindResource("SettingsNav"), Content = name,
                Tag = selected ? "Selected" : null, Margin = new Thickness(0, 0, 0, 4) };
            AutomationProperties.SetName(button, name);
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) => { _registeredSettingsId = id; ShowPage(RegisteredSettingsPage); };
            _navigation.Children.Add(button);
        }
    }

    internal void RefreshRegisteredState()
    {
        if (_page != RegisteredSettingsPage) return;
        var item = RegisteredSettings().FirstOrDefault(i => i.Contribution.Id == _registeredSettingsId);
        if (!System.Text.Json.Nodes.JsonNode.DeepEquals(item?.Contribution.State, _settingsContributionState)) ShowPage(_page);
    }

    private IEnumerable<RegisteredContribution> RegisteredLayoutItems(ContributionKind kind) =>
        _app.Plugins?.Contributions.Where(c => c.Contribution.Kind == kind &&
            !(kind == ContributionKind.Page ? ContributionIds.Pages.Values : ContributionIds.Parts.Values).Contains(c.Contribution.Id)) ?? [];

    private bool LayoutVisible(RegisteredContribution item, string key)
    {
        if (RegistrationViews.Layout(S, item.Contribution.Id)?[key] is System.Text.Json.Nodes.JsonValue own && own.TryGetValue<bool>(out var value)) return value;
        string fallback = item.Contribution.Kind == ContributionKind.Page ? "page.visible" : "compact.visible";
        return PluginSettings.Read(S, item.PluginId, S.CurrentProfile)[fallback] is not System.Text.Json.Nodes.JsonValue node ||
            !node.TryGetValue<bool>(out var shown) || shown;
    }

    private static string LayoutKey(CompactStyle? style) => style switch
    {
        null => nameof(DeckSettings.PageOrder), CompactStyle.Capsule => nameof(DeckSettings.CapsuleOrder), _ => nameof(DeckSettings.NotchOrder)
    };

    private static string? LayoutId(Border row) => row.Tag switch
    {
        DeckPage page => ContributionIds.Pages[page], CompactPart part => ContributionIds.Parts[part], string id => id, _ => null
    };

    private void SaveLayoutOrder(Panel rows, CompactStyle? style)
    {
        var visible = rows.Children.OfType<Border>().ToList();
        Change(settings =>
        {
            string key = LayoutKey(style);
            RegistrationViews.StoreOrder(settings, key, visible.Select(LayoutId).OfType<string>().ToList());
            // Keep the enum projection in the same order, including known pages or parts whose package is temporarily absent.
            var ids = ((System.Text.Json.Nodes.JsonArray)settings.ContributionLayout[key]!).Select(n => (string)n!).ToList();
            if (style is { } kind)
            {
                var parts = ContributionIds.Parts.ToDictionary(pair => pair.Value, pair => pair.Key);
                settings.SetCompactOrder(kind, ids.Where(parts.ContainsKey).Select(id => parts[id]));
            }
            else
            {
                var pages = ContributionIds.Pages.ToDictionary(pair => pair.Value, pair => pair.Key);
                settings.PageOrder = ids.Where(pages.ContainsKey).Select(id => pages[id]).ToList();
            }
        });
    }

    private void AddRegisteredLayoutRows(StackPanel rows, CompactStyle? style, Action? reordered = null)
    {
        var extra = RegisteredLayoutItems(style == null ? ContributionKind.Page : ContributionKind.Compact).ToList();
        if (extra.Count == 0) return;
        var built = rows.Children.OfType<Border>().ToDictionary(row => LayoutId(row)!);
        var ids = RegistrationViews.Ordered(built.Keys, extra.Select(c => c.Contribution.Id), S.ContributionLayout[LayoutKey(style)]);
        string key = style == null ? "visible" : style == CompactStyle.Capsule ? "capsule.visible" : "notch.visible";
        foreach (var item in extra)
        {
            string id = item.Contribution.Id, title = RegistrationViews.Title(item);
            var handle = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
                VerticalAlignment = VerticalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
            var toggle = Toggle(title, LayoutVisible(item, key), enabled =>
            {
                Change(settings => RegistrationViews.Layout(settings, id, true)![key] = enabled);
                reordered?.Invoke();
            });
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(toggle, 1); grid.Children.Add(toggle); grid.Children.Add(handle);
            var row = new Border { Child = grid, Height = PartRowHeight, Tag = id,
                BorderBrush = UI.Brush(_palette.RowDivider), RenderTransform = new TranslateTransform() };
            AttachDrag(handle, title, () => rows, PartRowHeight, list => { SaveLayoutOrder(list, style); reordered?.Invoke(); },
                style == null ? ClosePageSizes : ClosePartOptions);
            built.Add(id, row);
        }
        rows.Children.Clear();
        foreach (var id in ids) rows.Children.Add(built[id]);
    }

    private void AddRegisteredCommands()
    {
        if (_app.Plugins is not { } runtime) return;
        var commands = runtime.Contributions.Where(c => c.Contribution.Kind is ContributionKind.Command or ContributionKind.Hotkey).ToList();
        if (commands.Count == 0) return;
        SectionTitle(Loc.T("插件操作", "Plugin actions"));
        foreach (var item in commands)
        {
            var id = item.Contribution.Id;
            var button = ActionButton(Loc.T("执行", "Run"), async () =>
            {
                var result = await runtime.ExecuteAsync(id, activation: item.Activation);
                if (!result.Success && result.Error is { } error) SaveStatus(error, true);
            });
            AutomationProperties.SetAutomationId(button, id);
            var title = RegistrationViews.Title(item);
            if (item.Contribution is { Kind: ContributionKind.Hotkey, Gesture: { Length: > 0 } gesture })
                title += " · " + gesture;
            Group(Row(title, button));
        }
    }
}
