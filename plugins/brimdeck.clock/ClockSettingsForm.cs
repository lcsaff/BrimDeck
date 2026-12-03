using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

namespace BrimDeck.Clock;

internal sealed class ClockSettingsForm(DesktopViewRequest request, ClockAppearance initial, IPluginContext context)
{
    private readonly ClockAppearance S = initial;
    private readonly List<(RadioButton Tile, ClockStyle Style)> _clockTiles = [];
    private readonly List<ContentControl> _visibilityPreviews = [];
    private IDesktopSettingsControls Ui => request.Controls!;

    private void Change(Action<ClockAppearance> update)
    {
        if (context.Lifetime.IsCancellationRequested) return;
        var previous = JsonSerializer.SerializeToNode(S)!.AsObject();
        update(S);
        var values = context.ReadSettings(request.ProfileId)?.AsObject() ?? [];
        foreach (var (key, value) in JsonSerializer.SerializeToNode(S)!.AsObject())
            if (!JsonNode.DeepEquals(previous[key], value)) values[key] = value?.DeepClone();
        context.WriteSettings(request.ProfileId, values);
    }

    internal FrameworkElement Build(string compact)
    {
        var panel = new StackPanel();
        if (compact is "notch" or "capsule")
        {
            var visibility = VisibilityControls(compact);
            AutomationProperties.SetAutomationId(visibility, "clock.visibility");
            panel.Children.Add(visibility);
            return panel;
        }
        panel.Children.Add(VisibilityControls("notch"));
        panel.Children.Add(VisibilityControls("capsule"));
        var heading = Ui.Label(Loc.T("时间样式", "Clock style")); heading.Margin = new Thickness(0, 0, 0, 10); panel.Children.Add(heading);
        // Each card shows only the time; its name is read by screen readers.
        var tiles = new UniformGrid { Columns = 3, Margin = new Thickness(-5, -5, -5, 9) };
        _clockTiles.Clear();
        foreach (var style in Enum.GetValues<ClockStyle>())
        {
            var tile = new RadioButton { Style = Ui.Style("SettingsClockTile"), GroupName = "ClockStyle" + compact, IsChecked = S.ClockStyle == style,
                Margin = new Thickness(5), Content = ClockPreview(style) };
            AutomationProperties.SetName(tile, Loc.T("时间样式 ", "Clock style ") + ClockFace.Title(style));
            tile.Checked += (_, _) => { Change(s => s.ClockStyle = style); RefreshClockTiles(); };
            tiles.Children.Add(tile); _clockTiles.Add((tile, style));
        }
        panel.Children.Add(tiles);
        // Shown only while the gradient is chosen, under the color row.
        var gradient = new StackPanel();
        RadioButton? gradientSwatch = null;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        ClockColor[] order = [ClockColor.White, ClockColor.Amber, ClockColor.Cyan, ClockColor.Pink, ClockColor.Lime, ClockColor.Custom, ClockColor.Gradient, ClockColor.Cover];
        foreach (var color in order)
        {
            string name = ColorName(color);
            var swatch = new RadioButton { Style = Ui.Style("SettingsClockSwatch"), GroupName = "ClockColor" + compact, IsChecked = S.ClockColor == color,
                Background = ColorSwatchFill(color), ToolTip = name, Margin = new Thickness(swatches.Children.Count == 0 ? 0 : 6, 0, 0, 0) };
            AutomationProperties.SetName(swatch, Loc.T("时间颜色 ", "Clock color ") + name);
            swatch.Checked += (_, _) =>
            {
                Change(s => s.ClockColor = color); RefreshClockTiles();
                gradient.Visibility = color == ClockColor.Gradient ? Visibility.Visible : Visibility.Collapsed;
            };
            if (color == ClockColor.Cover) swatch.Content = Ui.ColorGlyph(SampleCover, false);
            if (color == ClockColor.Gradient) gradientSwatch = swatch;
            if (color == ClockColor.Custom)
            {
                // Choosing this swatch also opens the picker; each later click opens it again.
                swatch.Content = Ui.ColorGlyph(ClockFace.Parse(S.ClockCustomColor), true);
                Ui.AttachColorPicker(swatch, () => S.ClockCustomColor, ClockColors.DefaultCustom, value =>
                {
                    Change(s => { s.ClockCustomColor = value; s.ClockColor = ClockColor.Custom; });
                    swatch.Background = ColorSwatchFill(ClockColor.Custom); swatch.Content = Ui.ColorGlyph(ClockFace.Parse(value), true); RefreshClockTiles();
                });
            }
            swatches.Children.Add(swatch);
        }
        panel.Children.Add(new Border { Height = 1, Background = Ui.Divider });
        panel.Children.Add(Ui.Row(Loc.T("颜色", "Color"), swatches));
        GradientOptions(gradient, compact, () => { if (gradientSwatch is not null) gradientSwatch.Background = ColorSwatchFill(ClockColor.Gradient); });
        gradient.Visibility = S.ClockColor == ClockColor.Gradient ? Visibility.Visible : Visibility.Collapsed;
        panel.Children.Add(gradient);
        panel.Children.Add(new Border { Height = 1, Background = Ui.Divider });
        panel.Children.Add(Ui.Toggle(Loc.T("24 小时制", "24-hour clock"), S.Clock24Hour, value => { Change(s => s.Clock24Hour = value); RefreshClockTiles(); }));
        panel.Children.Add(new Border { Height = 1, Background = Ui.Divider });
        panel.Children.Add(Ui.Toggle(Loc.T("显示秒数", "Show seconds"), S.ClockSeconds, value => { Change(s => s.ClockSeconds = value); RefreshClockTiles(); }));
        panel.Children.Add(new Border { Height = 1, Background = Ui.Divider });
        var date = DateOptions(compact);
        date.Visibility = S.ClockDate ? Visibility.Visible : Visibility.Collapsed;
        panel.Children.Add(Ui.Toggle(Loc.T("显示日期", "Show date"), S.ClockDate, value =>
        {
            Change(s => s.ClockDate = value); RefreshClockTiles();
            date.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }));
        panel.Children.Add(date);
        return panel;
    }

    private FrameworkElement VisibilityControls(string shape)
    {
        bool notch = shape == "notch";
        string key = notch ? nameof(DeckSettings.NotchClock) : nameof(DeckSettings.CapsuleClock);
        bool shown = context.ReadSettings(request.ProfileId)?[key] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<bool>(out var enabled)
            ? enabled : true;
        bool dedicated = request.Group is not ("notch" or "capsule");
        var title = dedicated ? (notch ? Loc.T("显示刘海时间", "Show notch clock") : Loc.T("显示胶囊时间", "Show capsule clock"))
            : Loc.T("显示时间", "Show clock");
        var panel = new StackPanel();
        var preview = new ContentControl { Content = ClockPreview(S.ClockStyle),
            Visibility = shown ? Visibility.Visible : Visibility.Collapsed, Focusable = false };
        _visibilityPreviews.Add(preview);
        var toggle = new CheckBox { Content = title, IsChecked = shown, Margin = new Thickness(0, 4, 0, 4), Style = Ui.Style("SettingsToggle") };
        AutomationProperties.SetAutomationId(toggle, key);
        var reset = new Button { Content = Loc.T("恢复默认", "Reset to default"), HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(toggle);
        panel.Children.Add(preview);
        panel.Children.Add(reset);
        toggle.Click += (_, _) => Save(toggle.IsChecked == true);
        reset.Click += (_, _) => Save(true);
        return panel;

        void Save(bool visible)
        {
            if (context.Lifetime.IsCancellationRequested) return;
            var values = context.ReadSettings(request.ProfileId)?.AsObject() ?? [];
            values[key] = visible;
            context.WriteSettings(request.ProfileId, values);
            toggle.IsChecked = visible;
            preview.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // Where the date stands, how it is written and where the weekday goes; shown while the date is on. Each choice is shown on the
    // style cards above.
    private StackPanel DateOptions(string compact)
    {
        var panel = new StackPanel();
        void Add(FrameworkElement row) { panel.Children.Add(new Border { Height = 1, Background = Ui.Divider }); panel.Children.Add(row); }
        Add(Ui.Choice(Loc.T("日期位置", "Date position"), S.ClockDatePosition,
            [(ClockDatePosition.Left, Loc.T("左侧", "Left")), (ClockDatePosition.Right, Loc.T("右侧", "Right")), (ClockDatePosition.Above, Loc.T("上方", "Above")), (ClockDatePosition.Below, Loc.T("下方", "Below"))],
            value => { Change(s => s.ClockDatePosition = value); RefreshClockTiles(); }, group: "ClockDatePosition" + compact));
        // Each format is shown as today's date in it, centred in a box as wide as the longest of them needs.
        var formats = Enum.GetValues<ClockDateFormat>();
        var texts = formats.Select(f => ClockDates.Text(DateTime.Today, f, ClockWeekday.Hidden, Loc.IsEnglish)).ToList();
        var format = new ComboBox { Style = Ui.Style("SettingsCombo"), HorizontalContentAlignment = HorizontalAlignment.Center,
            ItemsSource = texts, SelectedIndex = Array.IndexOf(formats, S.ClockDateFormat) };
        // The date is centred in the room left of the arrow (the box's own margins for left-aligned text), at the height its line takes
        // there: the centred box's margins and lift are for the time boxes' digits (SettingsCombo).
        format.ApplyTemplate();
        if (format.Template.FindName("Selection", format) is ContentPresenter selection) { selection.Margin = new Thickness(10, 0, 28, 0); selection.RenderTransform = Transform.Identity; }
        AutomationProperties.SetName(format, Loc.T("日期格式", "Date format")); Ui.StylePopup(format);
        format.SelectionChanged += (_, _) => { if (format.SelectedIndex >= 0) { Change(s => s.ClockDateFormat = formats[format.SelectedIndex]); RefreshClockTiles(); } };
        // The box is as wide as the longest format: every format lies hidden in its cell, in the same font, in that room with 4 DIP to
        // spare on each side.
        var fit = new Grid();
        foreach (var text in texts) fit.Children.Add(new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(14, 0, 32, 0), Visibility = Visibility.Hidden });
        fit.Children.Add(format);
        Add(Ui.Row(Loc.T("日期格式", "Date format"), fit));
        Add(Ui.Choice(Loc.T("星期", "Weekday"), S.ClockWeekday,
            [(ClockWeekday.Hidden, Loc.T("不显示", "Hidden")), (ClockWeekday.Before, Loc.T("在日期前", "Before")), (ClockWeekday.After, Loc.T("在日期后", "After"))],
            value => { Change(s => s.ClockWeekday = value); RefreshClockTiles(); }, group: "ClockWeekday" + compact));
        return panel;
    }

    // Every card shows 14:32:08 today in the chosen color, hour format and seconds, with the date as chosen, at twice the size of
    // the collapsed surface; a face too wide for its card at that size is made smaller to fit, clear of the chosen card's check mark.
    private FrameworkElement ClockPreview(ClockStyle style)
        => new Viewbox { StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(26, 0, 26, 0),
            // Drawn at that size, not scaled up afterwards, so it lies on whole pixels as the collapsed row's does.
            Child = new ClockFace(S with { ClockStyle = style }, request with { Scale = 2, PreviewTime = DateTime.Today.AddHours(14).AddMinutes(32).AddSeconds(8) }) };
    // The cards are made again one at a time, each after what is waiting to be drawn, so the slide of the choice that changed them
    // is not held up; a later change supersedes the cards still waiting.
    private int _tileRefresh;
    private void RefreshClockTiles()
    {
        int refresh = ++_tileRefresh;
        foreach (var preview in _visibilityPreviews) preview.Content = ClockPreview(S.ClockStyle);
        foreach (var (tile, style) in _clockTiles)
            tile.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (refresh == _tileRefresh) tile.Content = ClockPreview(style); });
    }
    private static string ColorName(ClockColor color) => color switch
    {
        ClockColor.Amber => Loc.T("琥珀", "Amber"), ClockColor.Cyan => Loc.T("青色", "Cyan"), ClockColor.Pink => Loc.T("粉色", "Pink"),
        ClockColor.Lime => Loc.T("柠檬绿", "Lime"), ClockColor.Gradient => Loc.T("渐变", "Gradient"), ClockColor.Cover => Loc.T("跟随封面", "Cover color"),
        ClockColor.Custom => Loc.T("自定义颜色", "Custom color"), _ => Loc.T("主题默认色", "Theme default")
    };
    // The cover swatch shows a sample cover color under its note.
    private Brush ColorSwatchFill(ClockColor color) => color switch
    {
        ClockColor.Gradient => ClockFace.Fill(S.ClockGradient.Select(ClockFace.Parse).ToList()),
        ClockColor.Custom => ClockFace.Fill([ClockFace.Parse(S.ClockCustomColor)]),
        ClockColor.Cover => ClockFace.Fill([SampleCover]),
        // As the panel draws them on the current theme's surface.
        _ => ClockFace.Fill([request.Readable(ClockFace.ColorOf(request.Palette.ClockPreset(color)), PanelThemes.TextContrast)])
    };
    private static readonly Color SampleCover = Color.FromRgb(0xE0, 0xA4, 0x8C);
    // The gradient row: preset gradients, then the three colors of the current gradient, each opening the picker.
    private void GradientOptions(StackPanel host, string compact, Action changed)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var presets = new List<(RadioButton Button, string[] Stops)>();
        var stops = new List<Button>();
        bool updating = false;
        void Refresh()
        {
            updating = true;
            foreach (var (button, colors) in presets) button.IsChecked = colors.SequenceEqual(S.ClockGradient, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < stops.Count; i++) stops[i].Foreground = new SolidColorBrush(ClockFace.Parse(S.ClockGradient[i]));
            updating = false;
            changed(); RefreshClockTiles();
        }
        // The current panel theme's presets; switching themes carries a chosen preset over to the new theme's (ApplyMatching).
        foreach (var themed in request.Palette.ClockGradients)
        {
            string name = themed.DisplayName; string[] colors = [.. themed.Stops];
            var preset = new RadioButton { Style = Ui.Style("SettingsClockSwatch"), GroupName = "ClockGradient" + compact, ToolTip = name,
                Background = ClockFace.Fill(colors.Select(ClockFace.Parse).ToList()), Margin = new Thickness(line.Children.Count == 0 ? 0 : 6, 0, 0, 0),
                IsChecked = colors.SequenceEqual(S.ClockGradient, StringComparer.OrdinalIgnoreCase) };
            AutomationProperties.SetName(preset, Loc.T("预设渐变 ", "Preset gradient ") + name);
            preset.Checked += (_, _) => { if (updating) return; Change(s => s.ClockGradient = [.. colors]); Refresh(); };
            presets.Add((preset, colors)); line.Children.Add(preset);
        }
        line.Children.Add(new Border { Width = 1, Height = 20, Background = Ui.Divider, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        string[] names = [Loc.T("起始颜色", "Start color"), Loc.T("中间颜色", "Middle color"), Loc.T("结束颜色", "End color")];
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var stop = new Button { Style = Ui.Style("SettingsColorButton"), Foreground = new SolidColorBrush(ClockFace.Parse(S.ClockGradient[i])), ToolTip = names[i], Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0) };
            AutomationProperties.SetName(stop, Loc.T("渐变", "Gradient ") + names[i]);
            // "默认" restores this stop of the theme's first preset gradient.
            var fallback = request.Palette.ClockGradients[0].Stops[index];
            Ui.AttachColorPicker(stop, () => S.ClockGradient[index], fallback, value => { Change(s => s.ClockGradient[index] = value); Refresh(); });
            stops.Add(stop); line.Children.Add(stop);
        }
        host.Children.Add(new Border { Height = 1, Background = Ui.Divider });
        host.Children.Add(Ui.Row(Loc.T("渐变", "Gradient"), line));
    }
}
