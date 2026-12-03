using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Notices;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

internal static partial class Program
{
    private static async Task CheckNoticeSettings(string data)
    {
        const string id = "brimdeck.notices";
        var settings = new DeckSettings { NoticeIsland = false, NoticesPage = false, NoticeHistory = false };
        var store = new Store
        {
            OnWrite = (_, _, value) => settings.NoticesPausedUntil = (DateTimeOffset?)value?["NoticesPausedUntil"]
        };
        await using var runtime = new PluginRuntime(new Version(1, 4, 0), store);
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "notices.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var plugin = new NoticesPlugin();
        runtime.Load([new(manifest, () => plugin)]);
        if (!runtime.Contributions.Any(item => item.Contribution.Id == "brimdeck.notices.open-key") ||
            !runtime.Contributions.Any(item => item.Contribution.Id == "brimdeck.notices.pause-tray"))
            throw new InvalidOperationException("The notice package must register its own shortcut and tray action.");
        var shown = new List<NoticeInput>();
        var withdrawn = new List<string?>();
        plugin.Bind(new(() => settings, Dispatcher.CurrentDispatcher, data, shown.Add, _ => { }, (_, _) => null, _ => null)
            { Withdraw = withdrawn.Add });
        settings.NoticesPage = true;
        var notice = plugin.Post(new NoticeInput
        {
            AppKey = "cli:Fixture source", AppName = "Fixture source", InstanceKey = "fixture",
            Origin = NoticeOrigin.Cli, Title = "searchable fixture notice"
        }).Notice!;
        var font = new FontFamily("Segoe UI");
        var request = new DesktopViewRequest(new(), 1, PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!), false, null, (color, _) => color, font, _ => font)
            { Controls = new NoticeFixtureControls() };
        var form = plugin.CreateView("brimdeck.notices.settings", request)!;
        var group = Children(form).OfType<Expander>().SingleOrDefault(entry => Equals(entry.Header, "Fixture source"));
        Check(group is not null, "independent notice settings list sources discovered by the active hub");
        var switchReceive = Children(group!).OfType<CheckBox>().Single(input => Equals(input.Content, Loc.T("接收", "Receive")));
        store.Write(id, null, new JsonObject { ["NoticeApps"] = JsonSerializer.SerializeToNode(new[]
        {
            new NoticeAppRule { Key = "cli:Other", Name = "Other", Level = NoticeLevel.Silent }
        }) });
        switchReceive.IsChecked = false;
        switchReceive.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var rules = store.Read(id, null)?["NoticeApps"]?.Deserialize<List<NoticeAppRule>>() ?? [];
        Check(rules is [{ Key: "cli:Other", Level: NoticeLevel.Silent }, { Key: "cli:Fixture source", Enabled: false }],
            "editing a discovered source preserves other saved notice rules");

        var page = plugin.CreateView("brimdeck.notices.page", request)!;
        var search = Children(page).OfType<TextBox>().Single();
        search.Text = "absent";
        Check(!HasTitle(), "standalone notice view filters its displayed entries");
        search.Text = "fixture notice";
        Check(HasTitle(), "standalone notice view restores matching entries");
        var mark = Children(page).OfType<Button>().Single(button => Equals(button.Content, Loc.T("全部标为已读", "Mark all read")));
        mark.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(notice.Viewed && plugin.Hub.UnviewedCount == 0, "standalone notice view marks all entries read");

        settings.NoticeIsland = true;
        NoticeInput input = new()
        {
            AppKey = "cli:Fixture source", AppName = "Fixture source", InstanceKey = "presentation",
            Origin = NoticeOrigin.Cli, Title = "visible fixture notice"
        };
        var live = plugin.Post(input).Notice!;
        Check(shown is [{ InstanceKey: "presentation" }] && plugin.DismissPresentation(input.InstanceKey) &&
            live.Viewed && withdrawn is ["presentation"], "typed presentation dismissal withdraws the matching notification and marks it read");

        plugin.Pause(TimeSpan.FromMilliseconds(350));
        plugin.Post(input with { InstanceKey = "during-pause" });
        Check(plugin.Paused && shown.Count == 1, "pause leaves the new notice in the hub without presenting");
        await Task.Delay(600);
        Check(!plugin.Paused && shown is [_, { InstanceKey: "quiet-summary" }], "pause expiry publishes one summary without a host refresh");

        bool HasTitle() => Children(page).OfType<TextBlock>().Any(line => line.Text == notice.Title);
        static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
    }

    private sealed class NoticeFixtureControls : IDesktopSettingsControls
    {
        public Style Style(string key) => new();
        public FrameworkElement Label(string text) => new TextBlock { Text = text };
        public Brush Divider => Brushes.Transparent;
        public FrameworkElement Row(string title, FrameworkElement content) => new StackPanel { Children = { Label(title), content } };
        public FrameworkElement Toggle(string title, bool value, Action<bool> change)
        {
            var check = new CheckBox { Content = title, IsChecked = value };
            check.Click += (_, _) => change(check.IsChecked == true);
            return check;
        }
        public FrameworkElement Choice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull
            => Label(title);
        public void StylePopup(ComboBox combo) { }
        public FrameworkElement ColorGlyph(Color color, bool edit) => new Border();
        public void AttachColorPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply) { }
    }
}
