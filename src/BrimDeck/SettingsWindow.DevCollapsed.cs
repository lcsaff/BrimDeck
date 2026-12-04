using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private Grid? _styleOptions;
    private readonly Dictionary<CompactStyle, RadioButton> _compactStyleCards = [];
    private readonly HashSet<string> _openCompactOptions = new(StringComparer.Ordinal);
    public static string StyleName(CompactStyle style) => style switch { CompactStyle.Notch => Loc.T("刘海", "Notch"), CompactStyle.Capsule => Loc.T("胶囊", "Capsule"), _ => Loc.T("指示条", "Indicator") };

    private void CollapsedDev(RegisteredContribution[] registrations)
    {
        SectionTitle(Loc.T("快捷操作", "Shortcuts"));
        Group(GripDoubleClickRow());
        var notices = new StackPanel();
        AddPlacedForms(notices, registrations, "settings.appearance", "notices");
        if (notices.Children.Count > 0) { SectionTitle(Loc.T("通知", "Notices")); Group(notices); }
        SectionTitle(Loc.T("收起样式", "Collapsed style"));
        var styles = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 24) };
        _compactStyleCards.Clear();
        foreach (var style in Enum.GetValues<CompactStyle>())
        {
            var option = new RadioButton { Style = (Style)FindResource("SettingsChoice"), Margin = new Thickness(6, 3, 6, 0),
                GroupName = "CompactStyle", Tag = StyleName(style), IsChecked = S.Style == style,
                Content = CompactCard(style) };
            _compactStyleCards.Add(style, option);
            AutomationProperties.SetName(option, StyleName(style));
            AutomationProperties.SetAutomationId(option, "settings.style." + style.ToString().ToLowerInvariant());
            option.Checked += (_, _) =>
            {
                var previous = S.Style;
                if (previous != style) ChangeDev(next => next.Style = style);
                ShowStyleOptionsDev(style, previous, registrations);
                if (_preview) StartCollapsedPreview();
            };
            styles.Children.Add(option);
        }
        Target.Children.Add(styles);
        _styleOptions = new Grid();
        Target.Children.Add(_styleOptions);
        ShowStyleOptionsDev(S.Style, null, registrations);
    }

    private FrameworkElement CompactCard(CompactStyle style) => DevCompactPreview.Create(style, _palette.Dark,
        _app.HasContribution("brimdeck.clock.compact") && S.ShowsClock(style), _app.HasContribution("brimdeck.usage.compact"));

    private void ShowStyleOptionsDev(CompactStyle style, CompactStyle? previous, RegisteredContribution[] registrations)
    {
        if (_styleOptions is not { } host) return;
        var incoming = CollectDev(() =>
        {
            if (style == CompactStyle.Line)
            {
                var indicators = new StackPanel(); AddPlacedForms(indicators, registrations, "settings.appearance", "indicator");
                if (indicators.Children.Count > 0) { SectionTitle(Loc.T("显示内容 · ", "Content · ") + StyleName(style)); Group(indicators); }
                SectionTitle(Loc.T("展开 · ", "Opening · ") + StyleName(style));
                Group(LineOpensRow());
            }
            else
            {
                SectionTitle(Loc.T("显示内容 · ", "Content · ") + StyleName(style));
                Group(DevCompactRows(style, registrations));
            }
            CollapsedSizeOptions(style);
        });
        AutomationProperties.SetAutomationId(incoming, "settings.appearance." + style.ToString().ToLowerInvariant());
        SwapOptions(host, incoming, previous is { } from && from != style ? (style > from ? 1 : -1) : 0);
    }

    private StackPanel DevCompactRows(CompactStyle style, RegisteredContribution[] registrations)
    {
        string key = style == CompactStyle.Notch ? nameof(S.NotchOrder) : nameof(S.CapsuleOrder);
        string slot = style == CompactStyle.Notch ? "notch" : "capsule";
        var compact = registrations.Where(item => item.Contribution.Kind == ContributionKind.Compact).ToDictionary(item => item.Contribution.Id, StringComparer.Ordinal);
        var order = RegistrationViews.Ordered([], compact.Keys, S.ContributionLayout[key]).Where(compact.ContainsKey).ToArray();
        var rows = new StackPanel();
        var mounted = new HashSet<string>();
        var closeOptions = new List<Action>();
        foreach (var id in order)
        {
            var item = compact[id];
            string title = RegistrationViews.Title(item);
            var line = new Grid { Background = Brushes.Transparent, MinHeight = 44 };
            var row = new Border { Child = line, Tag = id, RenderTransform = new TranslateTransform(), BorderBrush = UI.Brush(_palette.RowDivider) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) });
            line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var handle = new GripHandle { Width = 22, Child = Grip(TextTertiary), Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 15, 0, 0) };
            line.Children.Add(handle);
            var settingsProvider = _app.Plugins?.GetProvider<IDesktopCompactSettings>(id, item.Activation);
            var ownForm = settingsProvider?.OwnsVisibility(id) == true
                ? registrations.FirstOrDefault(form => form.PluginId == item.PluginId && form.Contribution.Kind == ContributionKind.Settings
                    && RegistrationViews.SettingsPlacements(_app, form).Any(placement => placement.Page == "settings.appearance" && placement.Group == slot)) : null;
            if (ownForm is not null)
            {
                _placedFormStates[ownForm.Contribution.Id] = (ownForm.Activation, ownForm.Contribution.State?.DeepClone());
                var view = CreateSettingsForm(ownForm, slot);
                if (settingsProvider!.DescribeOptions(id, style) is { } options)
                    closeOptions.Add(AddCompactOptions(row, line, handle, ownForm, view, options, title, style,
                        RegistrationViews.Shown(_app, S, S.CurrentProfile, item, style)));
                else
                { Grid.SetColumn(view, 1); Grid.SetColumnSpan(view, 2); line.Children.Add(view); }
                mounted.Add(ownForm.Contribution.Id);
            }
            else
            {
                string? help = settingsProvider?.Help(id);
                var label = SettingLabel(title,help is null?null:()=>help); Grid.SetColumn(label, 1); line.Children.Add(label);
                var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
                    IsChecked = RegistrationViews.Shown(_app, S, S.CurrentProfile, item, style) };
                AutomationProperties.SetName(toggle, title);
                AutomationProperties.SetAutomationId(toggle, id + "." + slot + ".visible");
                toggle.Click += (_, _) => ChangeDev(next => RegistrationViews.Layout(next, id, true)![slot + ".visible"] = toggle.IsChecked == true);
                Grid.SetColumn(toggle, 2); line.Children.Add(toggle);
            }
            AttachDrag(handle, title, () => rows, 44, list =>
            {
                var reordered = list.Children.OfType<Border>().Select(row => row.Tag).OfType<string>().ToArray();
                ChangeDev(next =>
                {
                    RegistrationViews.StoreOrder(next, key, reordered);
                    var complete = next.ContributionLayout[key]!.AsArray().Select(node => (string)node!).ToArray();
                    ContributionIds.SyncLegacyOrder(next, key, complete);
                });
            }, () => closeOptions.ForEach(close => close()));
            rows.Children.Add(row);
        }
        UpdateDividers(rows);
        foreach (var form in registrations.Where(form => form.Contribution.Kind == ContributionKind.Settings && !mounted.Contains(form.Contribution.Id)
            && RegistrationViews.SettingsPlacements(_app, form).Any(placement => placement.Page == "settings.appearance" && placement.Group == slot)))
        {
            _placedFormStates[form.Contribution.Id] = (form.Activation, form.Contribution.State?.DeepClone());
            rows.Children.Add(CreateSettingsForm(form, slot));
        }
        if (rows.Children.Count == 0) rows.Children.Add(TextLine(Loc.T("尚未启用提供收起内容的插件。", "No plugins with collapsed content are enabled."), 12, TextSecondary));
        return rows;
    }

    private Action AddCompactOptions(Border row, Grid line, Border handle, RegisteredContribution form,
        FrameworkElement view, DesktopCompactOptions options, string title, CompactStyle style, bool shown)
    {
        const double rowHeight = 44;
        line.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        handle.VerticalAlignment = VerticalAlignment.Center;
        handle.Margin = new Thickness(0);
        AutomationProperties.SetAutomationId(row, form.Contribution.Id);

        var card = new Border { Background = UI.Brush(Inset), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 0), Margin = new Thickness(0, 0, 0, 12), Child = view };
        Grid.SetRow(card, 1); Grid.SetColumnSpan(card, 3); line.Children.Add(card);

        Button arrow = null!;
        arrow = ChevronButton(options.Label, () => Show(card.Visibility != Visibility.Visible));
        arrow.Margin = new Thickness(2, 0, 0, 0);
        AutomationProperties.SetAutomationId(arrow, form.Contribution.Id + ".options");
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(SettingLabel(title)); heading.Children.Add(arrow);
        Grid.SetColumn(heading, 1); line.Children.Add(heading);

        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = shown,
            Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        AutomationProperties.SetAutomationId(toggle, options.ToggleId);
        AutomationProperties.SetAutomationId(heading, options.SearchId);
        Grid.SetColumn(toggle, 2); line.Children.Add(toggle);
        toggle.Click += (_, _) =>
        {
            bool enabled = toggle.IsChecked == true;
            ChangeDev(next => options.SetVisible(next, enabled));
            Enable(enabled);
            if (_compactStyleCards.TryGetValue(style, out var preview)) preview.Content = CompactCard(style);
        };
        line.MouseLeftButtonDown += (_, args) =>
        {
            if (args.GetPosition(line).Y >= rowHeight) return;
            Show(card.Visibility != Visibility.Visible);
            args.Handled = true;
        };
        Enable(shown);
        Show(_openCompactOptions.Contains(form.Contribution.Id));
        return () => Show(false);

        void Enable(bool enabled) { card.IsEnabled = enabled; card.Opacity = enabled ? 1 : .45; }
        void Show(bool open)
        {
            if (open) _openCompactOptions.Add(form.Contribution.Id);
            else _openCompactOptions.Remove(form.Contribution.Id);
            card.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            PointArrow(arrow, open);
            row.Height = open ? double.NaN : rowHeight;
        }
    }

    private static void SwapOptions(Grid host, FrameworkElement incoming, int direction)
    {
        var outgoing = host.Children.OfType<FrameworkElement>().LastOrDefault();
        double width = host.ActualWidth;
        if (outgoing is null || direction == 0 || width <= 0 || !Soft.Enabled) { host.Children.Clear(); host.Children.Add(incoming); return; }
        foreach (var leaving in host.Children.OfType<FrameworkElement>().Where(child => child != outgoing).ToList()) host.Children.Remove(leaving);
        host.ClipToBounds = true; outgoing.IsHitTestVisible = false; host.Children.Add(incoming);
        var leave = outgoing.RenderTransform as TranslateTransform ?? new TranslateTransform(); outgoing.RenderTransform = leave;
        var enter = new TranslateTransform(direction * width, 0); incoming.RenderTransform = enter;
        DoubleAnimation Slide(double to) => new(to, TimeSpan.FromMilliseconds(300)) { EasingFunction = Soft.Out };
        var leaveMotion = Slide(-direction * width); leaveMotion.Completed += (_, _) => host.Children.Remove(outgoing);
        var enterMotion = Slide(0); enterMotion.Completed += (_, _) => { if (host.Children.Count == 1) host.ClipToBounds = false; };
        leave.BeginAnimation(TranslateTransform.XProperty, leaveMotion); enter.BeginAnimation(TranslateTransform.XProperty, enterMotion);
    }

    private FrameworkElement LineOpensRow()
    {
        return MusicChoice(Loc.T("展开为", "Opens"), S.LineOpens,
            new[] { (IndicatorOpens.Panel, Loc.T("面板", "Panel")), (IndicatorOpens.Capsule, StyleName(CompactStyle.Capsule)), (IndicatorOpens.Notch, StyleName(CompactStyle.Notch)) },
            value => ChangeDev(next => next.LineOpens = value), width: 324,
            help: Loc.T("指示条先变成胶囊或刘海，点击后再打开面板。显示的内容在对应样式中设置。", "The indicator first turns into the capsule or the notch; click it to open the panel. Set what it shows under that style."));
    }
}
