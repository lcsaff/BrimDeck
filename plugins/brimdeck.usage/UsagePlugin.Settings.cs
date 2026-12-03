using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using JsonValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck.Usage;

public sealed partial class UsagePlugin
{
    private readonly Dictionary<ProviderId, CancellationTokenSource> _signInCancellations = [];

    private FrameworkElement SettingsView(UsageEnvironment environment, DesktopViewRequest request, IDesktopSettingsControls controls)
    {
        var form = new StackPanel();
        var settings = environment.Settings();
        var profile = request.ProfileId;
        void SetProfileOption(string option, JsonNode value)
        {
            var options = _context.ReadSettings(profile)?.AsObject() ?? [];
            options[option] = value;
            _context.WriteSettings(profile, options);
        }
        bool Flag(string key, bool fallback) => request.Options[key] is JsonValue node && node.TryGetValue<bool>(out var value) ? value : fallback;
        if (profile is not null)
        {
            form.Children.Add(controls.Section(Loc.T("提示", "Notifications")));
            form.Children.Add(controls.Group(controls.Toggle(Loc.T("预警和告警提示", "Warning and critical notices"),
                Flag(nameof(DeckSettings.QuotaAlerts), settings.QuotaAlerts), value => SetProfileOption(nameof(DeckSettings.QuotaAlerts), value),
                Loc.T($"某个应用的已用比例升到预警（{AppPresets.WarningPercent:0}%）或告警（{AppPresets.CriticalPercent:0}%）时，以通知形式在岛上显示名称、比例和重置时间，并记入通知页。比例按“配额显示”中的设置显示已用或剩余。通知未开启时不提示。",
                    $"When an app's used share rises to the warning ({AppPresets.WarningPercent:0}%) or critical ({AppPresets.CriticalPercent:0}%) level, a notice shows its name, share and reset time on the island and is kept on the notices page. The share is used or left as set under Quota display. Nothing shows while notices are off."))));
        }
        form.Children.Add(controls.Section(Loc.T("数据来源", "Data sources")));
        form.Children.Add(controls.Group(controls.Toggle(Loc.T("同步 WSL 中的用量统计", "Include usage from WSL"), settings.IncludeWsl,
            enabled => SetOption(nameof(DeckSettings.IncludeWsl), enabled),
            Loc.T("开启后，会读取已安装的 WSL 子系统中 Claude Code 和 Codex CLI 的会话记录，并计入 Token 用量与费用统计。读取时会唤醒尚未运行的 WSL 子系统，默认关闭。",
                "When on, the Claude Code and Codex CLI session records inside installed WSL distributions are read and counted in token usage and cost. Reading wakes a distribution that is not running, so this is off by default."))));
        if (profile is not null)
        {
            var style = request.Options[nameof(DeckSettings.QuotaRingStyle)] is JsonValue choice && choice.TryGetValue<int>(out var selected)
                ? (QuotaRingStyle)selected : settings.QuotaRingStyle;
            form.Children.Add(controls.Section(Loc.T("配额显示", "Quota display")));
            form.Children.Add(controls.Group(
                controls.Segments(Loc.T("环的样式", "Ring style"), style,
                    new[] { (QuotaRingStyle.Single, Loc.T("单环", "Single")), (QuotaRingStyle.Nested, Loc.T("多环", "Nested")) },
                    value => SetProfileOption(nameof(DeckSettings.QuotaRingStyle), (int)value), "usage.ring-style", 200, Loc.T("单环：每个应用一个环，默认显示已用比例最高的一项额度。\n多环：每个应用最多三个环，分别显示不同的额度。\n各环显示哪项额度，在下方展开该应用后设置。", "Single: one ring per app, showing its most used quota by default.\nNested: up to three rings per app, each showing a different quota.\nWhich quota each ring shows is set by expanding the app below.")),
                controls.Segments(Loc.T("显示已用或剩余", "Used or left"), Flag(nameof(DeckSettings.QuotaRingRemaining), settings.QuotaRingRemaining),
                    new[] { (false, Loc.T("已用额度", "Used")), (true, Loc.T("剩余额度", "Left")) },
                    value => SetProfileOption(nameof(DeckSettings.QuotaRingRemaining), value), "usage.ring-remaining", 200, Loc.T("已用额度：显示已用的比例，用得越多，配额环和进度条越长。\n剩余额度：显示剩余的比例，用得越多，配额环和进度条越短。\n配额环、展开面板的进度条和百分比、积分等计数的已用或剩余数量、配额提醒都按这里显示；余额、扣费等金额不受影响。", "Used: shows the share used; the more is used, the longer the rings and bars.\nLeft: shows the share left; the more is used, the shorter the rings and bars.\nApplies to quota rings, panel bars and percentages, counts such as credits, and quota notices. Balances and amounts spent are unchanged.")),
                controls.Toggle(Loc.T("环内显示首字母", "Letter in the rings"), Flag(nameof(DeckSettings.QuotaRingLetters), settings.QuotaRingLetters),
                    value => SetProfileOption(nameof(DeckSettings.QuotaRingLetters), value),
                    Loc.T("在配额环中间显示应用名称的首字母，名称以下方“显示名称”一栏为准。", "Shows the first letter of the app's name inside its quota ring, taken from the Display name column below."))));
        }
        form.Children.Add(controls.Section(Loc.T("应用", "Apps")));
        var rows = new StackPanel();
        form.Children.Add(UsageSourceHeadings(request));
        var rowFrame = new Border { Child = rows, BorderThickness = new Thickness(0, 1, 0, 1), BorderBrush = controls.Divider };
        form.Children.Add(rowFrame);
        RenderRows();

        ProviderId newSource = ProviderId.Codex;
        var add=Button(Loc.T("添加应用", "Add app"), "usage.add-source", () =>
        {
            var options = Options();
            var apps = Apps(options);
            var entry = new AppEntry { QuotaSource = newSource, Enabled = !environment.Settings().ShownAppsFull };
            entry.Normalize();
            apps.Add(JsonSerializer.SerializeToNode(entry));
            SaveSettings(options);
            RenderRows();
        });
        add.Style=controls.Style("SettingsButton");add.HorizontalAlignment=HorizontalAlignment.Left;
        add.Margin=new Thickness(10,6,0,6);add.Padding=new Thickness(10,6,12,6);
        var addContent=new StackPanel {Orientation=Orientation.Horizontal};
        addContent.Children.Add(new System.Windows.Shapes.Path {Data=System.Windows.Media.Geometry.Parse("M 5,0 L 5,10 M 0,5 L 10,5"),Width=10,Height=10,Stroke=controls.Brush("SettingsTextSecondary"),StrokeThickness=1,VerticalAlignment=VerticalAlignment.Center});
        var addLabel=new TextBlock {Text=Loc.T("添加应用","Add app"),FontSize=12.5,Foreground=controls.Brush("SettingsTextSecondary"),Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        addContent.Children.Add(addLabel);add.Content=addContent;
        add.ToolTip=Loc.T($"同一配额来源或统计应用可以重复选择。已显示 {AppPresets.MaximumShownApps} 个应用时，新添加的应用默认不显示。",$"The same quota source or usage app can be chosen more than once. With {AppPresets.MaximumShownApps} apps shown, a new app is added switched off.");
        form.Children.Add(add);
        return form;

        void RenderRows()
        {
            rows.Children.Clear();
            _usageSourceRows.Clear();
            foreach (var entry in environment.Settings().Apps)
                rows.Children.Add(SourceRow(entry));
        }

        FrameworkElement SourceRow(AppEntry entry)
        {
            var id = entry.InstanceId;
            var source = entry.QuotaSource;
            var body = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            Grid.SetIsSharedSizeScope(body,true);
            var caption = new Expander { Header = entry.Name, Content = body, Margin = new Thickness(0) };
            AutomationProperties.SetAutomationId(caption, $"usage.source.{id:N}");
            var displayName = new TextBox { Text = entry.DisplayName, MaxLength = 64, Margin = new Thickness(6, 0, 6, 0), Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Style = controls.Style("SettingsField") };

            var original=new UsageSourceSettings(this,environment,controls,id,edit=>UpdateEntry(id,edit));
            if(original.Build(entry) is {} sourceDetails)body.Children.Add(sourceDetails);
            if(entry.UsageSource is ProviderId.Qoder or ProviderId.QoderCn)body.Children.Add(original.Qoder(entry.UsageSource));
            var remove = Button(Loc.T("移除", "Remove"), $"usage.source.remove.{id:N}", () =>
            {
                if(!controls.Confirm(Loc.T("移除应用","Remove app"),Loc.T($"将从看板移除“{entry.Name}”，连同它的颜色和来源设置。",$"This removes {entry.Name} from the panel, with its colors and sources."),Loc.T("移除","Remove")))return;
                var options = Options();var apps = Apps(options);if(Find(apps,id) is not{} row)return;
                environment.Secrets.Delete(id);apps.Remove(row);SaveSettings(options);RenderRows();
            });
            body.Children.Add(UsageRingDetails(entry,environment,request,controls,RenderRows));
            body.Children.Add(UsageOffPeakDetails(entry,environment,request,controls,RenderRows));
            return UsageSourceTableRow(entry, caption, displayName, remove, request, controls, rows,
                () => RenderRows(), edit => UpdateEntry(id, edit),
                ordered =>
                {
                    var options = Options(); var apps = Apps(options);
                    var saved = apps.OfType<JsonObject>().ToDictionary(row => Guid.Parse(row[nameof(AppEntry.InstanceId)]!.ToString()));
                    options[nameof(DeckSettings.Apps)] = new JsonArray(ordered.Where(saved.ContainsKey).Select(key => (JsonNode)saved[key].DeepClone()).ToArray());
                    SaveSettings(options);
                });
        }
    }

    private static bool OpenBrowser(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        try { using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return true; }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    private static Button Button(string label, string id, Action clicked)
    {
        var button = new Button { Content = label, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 3, 6, 3) };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => clicked();
        return button;
    }

    private JsonObject Options() => _context.ReadSettings(null)?.AsObject() ?? [];

    private static JsonArray Apps(JsonObject options)
    {
        if (options[nameof(DeckSettings.Apps)] is JsonArray rows) return rows;
        var created = new JsonArray();
        options[nameof(DeckSettings.Apps)] = created;
        return created;
    }

    private static JsonObject? Find(JsonArray rows, Guid instanceId) => rows.OfType<JsonObject>().FirstOrDefault(obj =>
        Guid.TryParse(obj[nameof(AppEntry.InstanceId)]?.ToString(), out var id) && id == instanceId);

    private void UpdateEntry(Guid id, Action<JsonObject> update)
    {
        var options = Options();
        if (Find(Apps(options), id) is not { } entry) return;
        update(entry);
        SaveSettings(options);
    }

    private void SetOption(string name, bool enabled)
    {
        var options = Options();
        options[name] = enabled;
        SaveSettings(options);
    }

    private void SaveSettings(JsonObject options)
    {
        _context.WriteSettings(null, options);
        UpdateSchedule();
        Changed?.Invoke();
    }
}
