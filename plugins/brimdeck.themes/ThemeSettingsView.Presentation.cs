using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck.Themes;

internal sealed partial class ThemeSettingsView
{
    private readonly Dictionary<(string Id, DaylightLook Look), PanelThemeDraft> _drafts = [];
    private readonly Dictionary<string, string> _draftNames = [];
    private bool _advancedOpen;
    private Button? _createTile, _undoAll;
    private Action? _saveEditedTheme;
    private static (string Chinese, string English, string[] Keys)[] TokenGroups =>
    [
        ("文字", "Text", ["textPrimary", "textSecondary", "textTertiary", "menuDetail"]),
        ("强调与状态", "Accent and states", ["accent", "onAccent", "danger", "success", "caution", "working", "reminder", "liked", "rangeFill"]),
        ("时间与律动条", "Clock and equalizer", ["clock", "equalizer"]),
        ("面板与收起形态", "Panel and collapsed view", ["surface", "rim", "shadow", "indicator", "indicatorProgress", "coverPlaceholder", "coverOutline"]),
        ("控件", "Controls", ["hairline", "track", "ringTrack", "fill", "fillSelected", "hover", "pressed", "outline", "input", "scrollThumb", "switchFill", "seekRail", "rowDivider", "rowHover"]),
        ("弹出层与提示", "Pop-ups and tooltips", ["popup", "popupBorder", "tooltip", "tooltipBorder", "bubble", "bubbleBorder"])
    ];
    private void Style(FrameworkElement control, string key)
    {
        if (request.Controls is { } controls) control.Style = controls.Style(key);
        else control.SetResourceReference(FrameworkElement.StyleProperty, key);
    }
    private TextBlock Text(string value, double size = 12, string color = "SettingsTextSecondary")
    {
        var text = new TextBlock { Text = value, FontSize = size, FontFamily = request.PanelFont, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, color); return text;
    }
    private void Section(StackPanel panel, string title, FrameworkElement? action = null)
    {
        FrameworkElement heading;
        if (request.Controls is { } controls) heading = controls.Section(title);
        else
        {
            var label = Text(title, 11); label.VerticalAlignment = VerticalAlignment.Center;
            heading = new Border { Height = 20, Margin = new Thickness(0, 0, 0, 6), Child = label };
        }
        if (action == null) panel.Children.Add(heading);
        else
        {
            var head = new DockPanel(); DockPanel.SetDock(action, Dock.Right); head.Children.Add(action); head.Children.Add(heading); panel.Children.Add(head);
        }
        if (!ReferenceEquals(panel, _cards)) return;
        var line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 12) };
        line.SetResourceReference(Border.BackgroundProperty, "SettingsDivider"); panel.Children.Add(line);
    }
    private static UniformGrid CardGrid() => new() { Columns = 3, Margin = new Thickness(-6, 0, -6, 18) };
    private void Group(StackPanel panel, IEnumerable<FrameworkElement> rows)
    {
        if (request.Controls is { } controls) { panel.Children.Add(controls.Group(rows.ToArray())); return; }
        var group = new StackPanel();
        foreach (var row in rows)
        {
            if (group.Children.Count > 0)
            {
                var divider = new Border { Height = 1 }; divider.SetResourceReference(Border.BackgroundProperty, "SettingsRowDivider"); group.Children.Add(divider);
            }
            group.Children.Add(row);
        }
        var frame = new Border { Child = group, Margin = new Thickness(0, 0, 0, 28), BorderThickness = new Thickness(0, 1, 0, 0) };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsDivider");
        panel.Children.Add(frame);
    }
    private FrameworkElement ThemeCard(string id, string title, PanelThemeInfo theme, string chosen)
    {
        var option = new RadioButton { Content = Sample(PanelThemes.Resolve(theme),"theme.card.preview."+id), Tag = title, GroupName = "PanelTheme",
            IsChecked = id == chosen, Margin = new Thickness(6, 3, 6, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        Style(option, "SettingsChoice");
        AutomationProperties.SetAutomationId(option, "panel-theme-" + id);
        AutomationProperties.SetName(option, Loc.T("面板主题 ", "Panel theme ") + title);
        option.Checked += (_, _) =>
        {
            if (lifetime.IsCancellationRequested || PanelThemes.NormalizeId(desktop.Profile(request.ProfileId).PanelTheme) == id) return;
            var next = desktop.Profile(request.ProfileId).Copy();
            PanelThemes.SwitchTheme(next, next.PanelTheme, PanelThemes.Resolve(Current()), id, PanelThemes.Resolve(theme));
            desktop.ApplyProfile(request.ProfileId, next); ShowDetails(); Edit(theme);
        };
        if (theme.Path == null) return option;
        option.Tag = "";
        var cell = new Grid(); cell.Children.Add(option);
        var edit = Button(title, "theme.edit." + id, () => { Edit(theme); _editor.BringIntoView(); });
        Style(edit, "SettingsLink"); edit.HorizontalAlignment = HorizontalAlignment.Center; edit.VerticalAlignment = VerticalAlignment.Bottom;
        edit.Margin = new Thickness(20, 0, 20, 10); cell.Children.Add(edit);
        return cell;
    }
    private void CustomCards(IReadOnlyList<PanelThemeInfo> users, string chosen)
    {
        var links = new StackPanel { Orientation = Orientation.Horizontal };
        var reload = Button(Loc.T("重新加载", "Reload"), "theme.reload", Reload); Style(reload, "SettingsLink"); links.Children.Add(reload);
        var guide = Button(Loc.T("主题制作指南 ↗", "Theme guide ↗"), "theme.guide", () =>
            desktop.Open("https://github.com/MoFeng2223/BrimDeck/blob/main/docs/" + (Loc.IsEnglish ? "en-US" : "zh-CN") + "/themes.md"));
        Style(guide, "SettingsLink"); links.Children.Add(guide);
        var folder = Button(Loc.T("打开主题文件夹", "Open themes folder"), "theme.folder", () =>
        { Directory.CreateDirectory(Folder); Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true }); });
        Style(folder, "SettingsLink"); links.Children.Add(folder);
        Section(_cards, Loc.T("自定义", "Custom"), links);
        var custom = CardGrid();
        foreach (var theme in users.Where(theme => theme.Usable)) custom.Children.Add(ThemeCard(theme.Id, theme.DisplayName, theme, chosen));
        _createTile = Button("", "theme.create", () =>
        {
            if (_drafts.Any(item => item.Key.Id == Current().Id && !item.Value.IsEmpty)) { _saveEditedTheme?.Invoke(); return; }
            var current = Current();
            var path = PanelThemes.CreateFromTemplate(Folder, PanelThemes.Resolve(current), current.BuiltIn ? current.Id : null, current.File);
            desktop.ReloadPanelAppearance();
            if (PanelThemes.LoadFolder(Folder).FirstOrDefault(theme => theme.Path == path) is { } created) Apply(created);
            ShowCards();
        });
        Style(_createTile, "SettingsAddCard"); _createTile.Content = null;
        _createTile.Tag = Loc.T("以当前主题新建", "New from current theme"); _createTile.Margin = new Thickness(6, 3, 6, 6);
        _createTile.HorizontalAlignment = HorizontalAlignment.Stretch;
        custom.Children.Add(_createTile); _cards.Children.Add(custom);
        foreach (var broken in users.Where(theme => !theme.Usable)) _cards.Children.Add(Text(broken.DisplayName + ": " + broken.Error, 11.5, "SettingsNegative"));
    }
    private void UpdateSaveTile(string id)
    {
        if (_createTile == null) return;
        bool pending = _drafts.Any(item => item.Key.Id == id && !item.Value.IsEmpty);
        _createTile.Tag = pending ? Loc.T("保存当前主题", "Save current theme") : Loc.T("以当前主题新建", "New from current theme");
        Style(_createTile, pending ? "SettingsSaveCard" : "SettingsAddCard");
        AutomationProperties.SetAutomationId(_createTile, pending ? "theme.save" : "theme.create");
        if (_undoAll != null) _undoAll.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
    }
    private void DiscardDrafts(string id)
    {
        foreach (var key in _drafts.Keys.Where(key => key.Id == id).ToArray()) _drafts.Remove(key);
        _draftNames.Remove(id); UpdateSaveTile(id);
    }
    private void ShowDetails()
    {
        _details.Children.Clear();
        var theme = Current();
        Section(_details, Loc.T("当前主题", "Current theme"));
        string shownName = desktop.Profile(request.ProfileId).PanelTheme == PanelThemes.SystemId ? Loc.T("跟随系统（当前：", "System (now: ") + theme.DisplayName + Loc.T("）", ")") : theme.DisplayName;
        var rows = new List<FrameworkElement> { Row(Loc.T("名称", "Name"), Text(shownName)) };
        if (theme.DisplayDescription.Length > 0) rows.Add(Row(Loc.T("说明", "About"), Text(theme.DisplayDescription)));
        ShowDaylight();
        var daylightRows = _daylight.Children.OfType<FrameworkElement>().ToArray();
        _daylight.Children.Clear(); rows.AddRange(daylightRows);
        if (theme.Path is { } path)
        {
            var open = Button(System.IO.Path.GetFileName(path) + " ↗", "theme.open." + theme.Id,
                () => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
            Style(open, "SettingsLink"); rows.Add(Row(Loc.T("文件", "File"), open));
        }
        foreach (var warning in PanelThemes.Warnings(theme.File)) rows.Add(Row(Loc.T("警告", "Warning"), Text(warning, 11.5, "SettingsNegative")));
        var adjustments = PanelThemes.Resolve(theme).Adjustments;
        if (adjustments.Count > 0)
        {
            var list = new StackPanel();
            foreach (var adjustment in adjustments) list.Children.Add(Text(adjustment.Describe(), 11.5));
            var expander = new Expander { Header = Loc.T($"已调整 {adjustments.Count} 项颜色", $"Adjusted {adjustments.Count} colors"), Content = list, HorizontalAlignment = HorizontalAlignment.Right };
            rows.Add(Row(Loc.T("可读性调整", "Readability adjustments"), expander));
        }
        Group(_details, rows);
    }
    private FrameworkElement ColorRow(string title, string note, TextBox input)
    {
        input.Visibility = Visibility.Collapsed;
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(input);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var swatch = new Ellipse { Width = 14, Height = 14, StrokeThickness = 1, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        swatch.SetResourceReference(Shape.StrokeProperty, "SettingsBorder");
        var label = Text(input.Text, 12, "SettingsTextPrimary"); label.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(swatch); line.Children.Add(label);
        var chip = new Button { Content = line, MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 12, 5) };
        Style(chip, "SettingsButton"); chip.SetResourceReference(Control.BackgroundProperty, "SettingsInput"); chip.SetResourceReference(Control.BorderBrushProperty, "SettingsInputBorder");
        AutomationProperties.SetName(chip, title + " " + input.Text);
        if (request.Controls is { } controls) controls.AttachColorPicker(chip, () => input.Text, "#FFFFFF", value => input.Text = value);
        else chip.Click += (_, _) => { input.Visibility = input.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; input.Focus(); };
        void Update()
        {
            label.Text = input.Text;
            if (ThemeColor.TryParse(input.Text, out var color)) swatch.Fill = ColorBrush(color);
        }
        input.TextChanged += (_, _) => Update(); Update();
        content.Children.Add(chip);
        var row = Row(title, content); row.ToolTip = note;
        if (row is Grid grid && grid.Children.OfType<StackPanel>().FirstOrDefault(child => Grid.GetColumn(child) == 0) is { } labels)
        {
            var detail = Text(note, 11, "SettingsTextTertiary");
            labels.Children.Add(detail); labels.Margin = new Thickness(0, 10, 12, 10);
        }
        return row;
    }
    private FrameworkElement EffectRow(string key, TextBox input, PanelPalette palette)
    {
        input.Visibility = Visibility.Collapsed;
        var limits = PanelThemes.EffectRange(key);
        double tick = key == "rimWidth" ? .25 : key is "shadowBlur" or "shadowDepth" or "pixel" ? 1 : .01;
        double original = PanelThemes.Effect(palette.Effects, key);
        double current = double.TryParse(input.Text, out var parsed) ? parsed : original;
        var row = new Grid { Height = 44 };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(174) }); row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var caption = request.Controls?.Label(EffectName(key)) ?? Text(EffectName(key)); caption.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(caption);
        var slider = new Slider { Minimum = limits.Min, Maximum = limits.Max, Value = current, SmallChange = tick,
            LargeChange = tick * 4, TickFrequency = tick, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        Style(slider, "SettingsSlider"); AutomationProperties.SetName(slider, EffectName(key)); Grid.SetColumn(slider, 1); row.Children.Add(slider);
        string Format(double value) => key is "shadowOpacity" or "scanlines" or "texture" ? (value * 100).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " %"
            : value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + (key == "rimWidth" ? " DIP" : "");
        var shown = Text(Format(current)); shown.Width = 64; shown.TextAlignment = TextAlignment.Right; shown.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(shown, 2); row.Children.Add(shown);
        var state = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), MinWidth = 104 };
        var mark = Text(Loc.T("修改未保存", "Unsaved"), 11.5, "SettingsAccent"); mark.VerticalAlignment = VerticalAlignment.Center; mark.Margin = new Thickness(0, 0, 10, 0);
        var undo = Button(Loc.T("撤销", "Undo"), "theme.undo.effect." + key, () => input.Text = original.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture));
        Style(undo, "SettingsLink"); state.Children.Add(mark); state.Children.Add(undo); Grid.SetColumn(state, 3); row.Children.Add(state); row.Children.Add(input);
        void Update()
        {
            if (!double.TryParse(input.Text, out var value)) return;
            shown.Text = Format(value); slider.Value = value;
            mark.Visibility = undo.Visibility = Math.Abs(value - original) > 1e-9 ? Visibility.Visible : Visibility.Collapsed;
        }
        slider.ValueChanged += (_, _) => input.Text = Math.Round(slider.Value, 4).ToString("0.###", System.Globalization.CultureInfo.CurrentCulture);
        input.TextChanged += (_, _) => Update(); Update(); return row;
    }
    private static string AppName(string key) => key switch
    {
        "claude" => "Claude", "codex" => "Codex", "antigravity" => "Antigravity", "cursor" => "Cursor", "zcode" => "ZCode", "dsh" => "DeepSeek Harness",
        "grokBot" => "Grok Bot", "kimi" => "Kimi Code", "opencode" => "OpenCode", "codeagent" => "CodeAgent", "commandcode" => "Command Code", "workbuddy" => "WorkBuddy", "qoder" => "Qoder", "qwenwork" => Loc.T("千问办公与 QwenWork", "QwenWork CN and QwenWork"), "trae" => "TRAE", "doubao" => Loc.T("豆包与 Dola", "Doubao and Dola"), "volcengine" => Loc.T("火山方舟与 BytePlus", "Volcengine Ark and BytePlus"), "manual" => Loc.T("手动填写的来源", "Sources entered by hand"), "other" => Loc.T("其他应用", "Other apps"),
        "warning" => Loc.T("预警", "Warning"), "critical" => Loc.T("告警", "Critical"), _ => key
    };

    private static Brush ColorBrush(ThemeColor color) => new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
    private FrameworkElement Sample(PanelPalette palette,string automationId="theme.preview")
    {
        if (request.Controls?.ThemePreview(palette) is { } original)
        {
            AutomationProperties.SetAutomationId(original, automationId);
            return original;
        }
        const double width = 180, height = 32;
        Brush Surface()
        {
            var stops = palette.Effects.SurfaceGradient;
            if (stops.Count < 2) return ColorBrush(palette.Surface);
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            for (int i = 0; i < stops.Count; i++) brush.GradientStops.Add(new((Color)ColorConverter.ConvertFromString(stops[i].Over(palette.Surface).ToString()), (double)i / (stops.Count - 1)));
            return brush;
        }
        Border Shape(double w, double h, double radius) => new() { Width = w, Height = h, CornerRadius = new(palette.Effects.Pixel > 0 ? 0 : radius),
            Background = Surface(), BorderBrush = Rim(), BorderThickness = new(palette.Effects.RimWidth), ClipToBounds = true };
        Brush Rim()
        {
            var stops = palette.Effects.RimGradient;
            if (stops.Count < 2) return ColorBrush(palette["rim"]);
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i < stops.Count; i++) brush.GradientStops.Add(new(Color.FromArgb(stops[i].A, stops[i].R, stops[i].G, stops[i].B), (double)i / (stops.Count - 1)));
            return brush;
        }
        var corner = new Grid();
        Border Bar(double w, double h, string key, double x, double y) => new() { Width = w, Height = h, CornerRadius = new(h / 2), Background = ColorBrush(palette[key]),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(x, y, 0, 0) };
        corner.Children.Add(Bar(46, 6, "textPrimary", 16, 16)); corner.Children.Add(Bar(70, 4, "textSecondary", 16, 28)); corner.Children.Add(Bar(22, 8, "accent", 96, 15));
        var panel = Shape(136, 64, 12); panel.Child = corner;
        panel.HorizontalAlignment = HorizontalAlignment.Right; panel.VerticalAlignment = VerticalAlignment.Bottom; panel.Margin = new(0, 0, -14, -26);
        var capsule = Shape(width, height, height / 2);
        capsule.HorizontalAlignment = HorizontalAlignment.Center; capsule.VerticalAlignment = VerticalAlignment.Center;
        var rings = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string[] keys = ["claude", "codex", "antigravity", "cursor"]; double[] amounts = [.47, .23, .16, .37];
        for (int i = 0; i < keys.Length; i++)
        {
            var circle = new Grid { Width = 12, Height = 12, Margin = new(i == 0 ? 0 : 8, 0, 0, 0) };
            circle.Children.Add(new Ellipse { Stroke = ColorBrush(palette["ringTrack"]), StrokeThickness = 2, Margin = new(1) });
            double angle = 2 * Math.PI * amounts[i];
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open()) { ctx.BeginFigure(new(6, 1), false, false); ctx.ArcTo(new(6 + 5 * Math.Sin(angle), 6 - 5 * Math.Cos(angle)), new(5, 5), 0, amounts[i] > .5, SweepDirection.Clockwise, true, false); }
            geometry.Freeze();
            circle.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Stroke = ColorBrush(palette.AppDefault(keys[i]) ?? palette["accent"]), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            rings.Children.Add(circle);
        }
        var time = new TextBlock { Text = "14:32", FontFamily = new FontFamily("Segoe UI"), FontSize = 12.5, FontWeight = FontWeights.SemiBold,
            Foreground = ColorBrush(palette["clock"]), VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0) };
        var row = new DockPanel { Margin = new(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(time, Dock.Right); row.Children.Add(time); row.Children.Add(rings); capsule.Child = row;
        var shadow = palette["shadow"];
        var glow = Shape(width, height, height / 2); glow.HorizontalAlignment = HorizontalAlignment.Center; glow.VerticalAlignment = VerticalAlignment.Center;
        glow.Effect = new DropShadowEffect { Direction = 270, Color = Color.FromRgb(shadow.R, shadow.G, shadow.B), BlurRadius = palette.Effects.ShadowBlur,
            ShadowDepth = palette.Effects.ShadowDepth, Opacity = palette.Effects.ShadowOpacity * shadow.A / 255d };
        var scene = new Grid { Width = 228, Height = 84, ClipToBounds = true, IsHitTestVisible = false };
        scene.Children.Add(panel); scene.Children.Add(glow); scene.Children.Add(capsule);
        var result = new Border { Height = 84, CornerRadius = new(9), ClipToBounds = true,
            Child = new Viewbox { Child = scene, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly } };
        result.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        AutomationProperties.SetAutomationId(result, automationId); return result;
    }
    private static int ThemeOrder(string id)
    {
        string[] order = ["one-dark-pro", "github-dark", "github-light", "dracula", "night-owl", "island-holiday", "island-holiday-2", "pixel-blocks", "cyberpunk-edgerunners"];
        int index = Array.IndexOf(order, id); return index < 0 ? int.MaxValue : index;
    }

}
