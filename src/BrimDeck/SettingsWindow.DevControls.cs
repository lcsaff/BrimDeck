// Shared settings presentation copied from upstream/dev (6b1be599), without business page builders.
using System.Diagnostics;
using System.IO;
using System.Globalization;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;
using BrimDeck.Core;
using BrimDeck.Native;
namespace BrimDeck;
internal sealed partial class SettingsWindow
{
    private DeckSettings S => _app.Settings;
    private SettingsPalette _palette => new(_settingsDark == true);
    private string TextPrimary => _palette.Primary;
    private string TextSecondary => _palette.Secondary;
    private string TextTertiary => _palette.Tertiary;
    private string Divider => _palette.Divider;
    private string Inset => _palette.Inset;
    private string Surface => _palette.Surface;
    private Panel? _devTarget;
    private Panel Target => _devTarget ?? _settingsBody;
    private static readonly Dictionary<string, string> AppDescriptions = new(StringComparer.OrdinalIgnoreCase);
    private const double PartHandleWidth = 40;
    private FontFamily SettingsFont(UiFontRole role) => S.SettingsFollowsFont ? Fonts.Of(role) : Fonts.PlainOf(role);
    private IDisposable? OwnFonts() => S.SettingsFollowsFont ? null : Fonts.Plain();
    private Border SegmentBorder(FrameworkElement content, bool onCard = false) => DevSegmentBorder(content, onCard);
    private static Path Stroke(string data, double width, double height, string color) => DevStroke(data, width, height, color);
    private int _page => CoreNavigation.FirstOrDefault(entry => entry.Id == _settingsPage)?.LegacyPage ?? -1;
    private void ShowPage(int page)
    {
        if (CoreNavigation.FirstOrDefault(entry => entry.LegacyPage == page) is { } entry)
            OpenSettingsRoute(entry.Id, null);
    }
    private StackPanel CollectDev(Action build)
    {
        var panel=new StackPanel(); var before=_devTarget; _devTarget=panel;
        try { build(); } finally { _devTarget=before; }
        if (panel.Children.OfType<FrameworkElement>().LastOrDefault() is Border last) last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
        return panel;
    }
    internal static UniformGrid Grip(string color)
    {
        var grip = new UniformGrid { Columns = 2, Rows = 3, Width = 9, Height = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i=0;i<6;i++) grip.Children.Add(new Ellipse { Width=2.4, Height=2.4, Fill=UI.Brush(color), HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center });
        return grip;
    }
    private FrameworkElement SettingLabel(string title, Func<string>? help = null)
    {
        var label = TextLine(title, 13, TextPrimary, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        if (help is null) return label;
        return new HelpHeading(label, HelpIcon(title, help, 14)) { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    }

    // The info icon that shows a setting's or a section's description on hover or focus.
    private FrameworkElement SmallHelp(string title,Func<string> help)
    {
        var mark=Stroke("M 6,1 A 5,5 0 1 1 6,11 A 5,5 0 1 1 6,1 Z M 6,5.4 V 8.4 M 6,3.6 V 3.7",12,12,TextTertiary);mark.StrokeThickness=1.1;
        var info=new HelpMark {Width=24,Height=24,Background=Brushes.Transparent,Margin=new Thickness(-2,-6,-6,-6),VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.Help,Focusable=true,Child=mark,FocusVisualStyle=(Style)FindResource("SettingsSmallHelpFocus")};
        AttachSettingHelp(info,title,help);return info;
    }

    private FrameworkElement HelpIcon(string title, Func<string> help, double size)
    {
        // The geometry is drawn for a 14 DIP box; smaller icons scale it so the circle stays centered and unclipped.
        var icon = Stroke("M 7,1 A 6,6 0 1 1 6.99,1 M 7,6.5 V 10 M 7,4 V 4.1", 14, 14, TextTertiary);
        if (size != 14) icon.LayoutTransform = new ScaleTransform(size / 14, size / 14);
        var info = new HelpMark
        {
            Width = size + 8, Height = 24, Margin = new Thickness(3, 0, 0, 0), Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center, Focusable = true, Cursor = Cursors.Help,
            Child = icon, FocusVisualStyle = (Style)FindResource("SettingsHelpFocus")
        };
        AttachSettingHelp(info, title, help);
        return info;
    }

    // An info mark (ⓘ). A Border has no automation peer, so a screen reader would find the mark's name and description empty:
    // this one reads as a button named for its setting ("开机自启动说明") with the description as its help text (AttachSettingHelp),
    // and invoking it opens or closes the description, as hovering or focusing it does.
    private sealed class HelpMark : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Button, () => AutomationProperties.GetName(this),
            () => { if (ToolTip is ToolTip tip) tip.IsOpen = !tip.IsOpen; });
    }

    private static void AttachSettingHelp(FrameworkElement info, string title, Func<string> help)
    {
        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 320 };
        var tooltip = new ToolTip { Content = description, PlacementTarget = info, Placement = PlacementMode.Bottom, HorizontalOffset = -4, VerticalOffset = 4 };
        // Made while the app's own fonts are asked for (the font row, or the whole window with the switch off), the description keeps them too.
        if (Fonts.IsPlain) tooltip.FontFamily = Fonts.Panel;
        info.ToolTip = tooltip;
        // An explicit help target should respond immediately, including when switching between nearby icons.
        ToolTipService.SetInitialShowDelay(info, 0);
        ToolTipService.SetBetweenShowDelay(info, 0);
        void UpdateHelp()
        {
            description.Text = help();
            AutomationProperties.SetHelpText(info, description.Text);
        }
        UpdateHelp();
        AutomationProperties.SetName(info, Loc.T(title + "说明", "About " + title));
        info.ToolTipOpening += (_, _) => UpdateHelp();
        // WPF normally keeps a tooltip open over the popup and the gap below its owner.
        // Help icons own the hover boundary; reopening here also handles immediate re-entry.
        info.MouseEnter += (_, _) => { UpdateHelp(); tooltip.IsOpen = true; };
        info.MouseLeave += (_, _) => tooltip.IsOpen = false;
        info.GotKeyboardFocus += (_, _) => { UpdateHelp(); tooltip.IsOpen = true; };
        info.LostKeyboardFocus += (_, _) => tooltip.IsOpen = false;
        info.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { tooltip.IsOpen = false; e.Handled = true; } };
        info.Unloaded += (_, _) => tooltip.IsOpen = false;
    }

    // A text field's keyboard focus: the field draws no outline of its own (FocusVisualStyle is off in SettingsNumber), so its frame
    // turns to the accent color while input has the focus. rest: the frame's color without focus.
    private void FieldFocus(Border frame, UIElement input, Func<Brush> rest) =>
        input.IsKeyboardFocusWithinChanged += (_, _) => frame.BorderBrush = input.IsKeyboardFocusWithin ? UI.Brush(_palette.Accent) : rest();


    private TextBlock Wordmark(double size)
    {
        var name = new TextBlock { FontFamily = SettingsFont(UiFontRole.Text), FontSize = size, Foreground = UI.Brush(TextPrimary) };
        name.Inlines.Add(new Run("Brim") { FontWeight = FontWeights.SemiBold });
        name.Inlines.Add(new Run("Deck") { FontWeight = FontWeights.Light, Foreground = UI.Brush(_palette.Dark ? "#C5C5CB" : "#565661") });
        AutomationProperties.SetName(name, "BrimDeck"); return name;
    }
    private Path CaptionIcon(string kind)
    {
        var data = kind switch { "minimize" => "M 1,6 L 11,6", "maximize" => "M 1,1 L 11,1 L 11,11 L 1,11 Z",
            "restore" => "M 4,1 L 11,1 L 11,8 M 1,4 L 8,4 L 8,11 L 1,11 Z", _ => "M 1,1 L 11,11 M 11,1 L 1,11" };
        var path = Stroke(data,12,12,TextSecondary);
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return path;
    }
    private FrameworkElement MusicChoice<T>(string title, T selected, (T Value, string Label)[] options, Action<T> change, bool enabled = true, bool keepPreview = false, string? help = null, double width = 292, string? group = null, bool onCard = false) where T : notnull
    {
        var strip = new UniformGrid { Columns = options.Length, Width = width, IsEnabled = enabled };
        if (group is not null) AutomationProperties.SetAutomationId(strip, group);
        if (keepPreview) KeepPreview(strip);
        foreach (var option in options)
        {
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = option.Label, GroupName = group ?? title, IsChecked = EqualityComparer<T>.Default.Equals(option.Value, selected) };
            AutomationProperties.SetName(choice, title + " " + option.Label); choice.Checked += (_, _) => change(option.Value); strip.Children.Add(choice);
        }
        // Only the options are turned off: the row's info mark still shows its description on hover.
        var segments = SegmentBorder(strip, onCard); segments.IsEnabled = enabled;
        return Row(title, segments, help: help is null ? null : () => help);
    }
    private TextBlock TextLine(string text, double size = 13, string color = "#F1F1F4", FontWeight? weight = null)
    {
        var block = UI.Line(text, size, color, weight); block.FontFamily = SettingsFont(UiFontRole.Panel);
        string? resource = color == TextPrimary ? "SettingsTextPrimary" : color == TextSecondary ? "SettingsTextSecondary" :
            color is "#F0A6AA" or "#B12E3A" ? "SettingsError" : null;
        if (resource is not null) block.SetResourceReference(TextBlock.ForegroundProperty, resource);
        return block;
    }

    private Button ActionButton(string text, Action action, bool primary = false)
    {
        var button = new Button { Content = text, Style = (Style)FindResource(primary ? "SettingsPrimaryButton" : "SettingsButton") };
        button.Click += (_, _) => action(); return button;
    }


    private const double SectionTitleHeight = 20, SectionTitleOverhang = 12;
    private void SectionTitle(string title, FrameworkElement? action = null, Func<string>? help = null)
    {
        var row = new Grid { Height = SectionTitleHeight, Margin = new Thickness(0, 0, 0, action is not null && Boxed(action) ? 13 : 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        static Border Overhanging(FrameworkElement child, HorizontalAlignment side) => new()
        {
            Child = child, HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -SectionTitleOverhang, 0, -SectionTitleOverhang)
        };
        var label = TextLine(title, 11, TextSecondary); label.VerticalAlignment = VerticalAlignment.Center;
        // An info icon right after the title, as the settings rows carry theirs.
        FrameworkElement heading = help is null ? label : new HelpHeading(label, HelpIcon(title, help, 13)) { HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.Add(Overhanging(heading, HorizontalAlignment.Left));
        if (action is not null)
        {
            action.VerticalAlignment = VerticalAlignment.Center;
            var holder = Overhanging(action, HorizontalAlignment.Right);
            Grid.SetColumn(holder, 1); row.Children.Add(holder);
        }
        Target.Children.Add(row);
    }

    // Whether a title's action shows a border: an outlined button, a bordered box, or a row holding one.
    private bool Boxed(FrameworkElement action)
    {
        var outline = (Style)FindResource("SettingsOutlineButton");
        bool Outlined(Style? style) => style is not null && (style == outline || Outlined(style.BasedOn));
        return action switch
        {
            Button button => Outlined(button.Style),
            Border border => border.BorderThickness != default || border.Child is FrameworkElement child && Boxed(child),
            Panel panel => panel.Children.OfType<FrameworkElement>().Any(Boxed),
            _ => false
        };
    }

    private void Group(params FrameworkElement[] rows) => GroupInto(Target, rows);

    // 同一套行/分隔线，但落进指定容器：用来做可折叠的高级分组（先建好，再整体显隐）。
    private void GroupInto(Panel host, params FrameworkElement[] rows)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            if (panel.Children.Count > 0) panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            panel.Children.Add(row);
        }
        host.Children.Add(new Border { Child = panel, Background = Brushes.Transparent, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0,1,0,0), Margin = new Thickness(0, 0, 0, 28) });
    }


    private Grid Row(string title, FrameworkElement control, FrameworkElement? subtitle = null, Func<string>? help = null)
    {
        var row = new Grid { MinHeight = 44, Margin = new Thickness(0), Tag = "settings.row" };
        row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, subtitle is null ? 0 : 10, 12, subtitle is null ? 0 : 10) };
        labels.Children.Add(SettingLabel(title, help));
        if (subtitle is not null) labels.Children.Add(subtitle);
        row.Children.Add(labels);
        control.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(control, 1); row.Children.Add(control);
        return row;
    }

    // keepPreview marks the switch alone as a preview control, so a press on the rest of the row still ends the preview.
    private FrameworkElement Toggle(string title, bool value, Action<bool> changed, bool enabled = true, string? help = null, bool keepPreview = false, string? automationId = null)
    {
        var toggle = new CheckBox { Content = TextLine(title, 13, TextPrimary, FontWeights.SemiBold), Style = (Style)FindResource("SettingsToggle"), IsChecked = value, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };

        if (automationId is not null) AutomationProperties.SetAutomationId(toggle, automationId);
        AutomationProperties.SetName(toggle, title); toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        if (help is not null)
        {
            toggle.Content = null; toggle.Padding = new Thickness(0);
            return Row(title, toggle, help: () => help);
        }
        return new Border { Child = toggle, Padding = new Thickness(0), Height = 44, Tag = "settings.row" };
    }


    private static void UpdateDividers(Panel rows)
    {
        for (int i = 0; i < rows.Children.Count; i++)
            if (rows.Children[i] is Border border) border.BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0);
    }


    private Button Link(string text, string url)
    {
        var link = ActionButton(text, () => UI.OpenUrl(url)); link.Style = (Style)FindResource("SettingsLink"); link.ToolTip = Uri.UnescapeDataString(url); return link;
    }


    private bool Confirm(string title, string message, string action, bool danger = true, FrameworkElement? subject = null)
    {
        var dialog = new Window { Title = title, Owner = this, Width = 400, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary), ResizeMode = ResizeMode.NoResize };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
        bool confirmed = false;
        dialog.Content = ConfirmFrame(dialog, title, message, action, danger, subject, chosen => { confirmed = chosen; dialog.Close(); }, out var cancel);
        // Cancel has the focus, so Enter alone does not delete.
        dialog.Loaded += (_, _) => cancel.Focus();
        dialog.ShowModal();
        return confirmed;
    }

    // The confirmation's content, apart from its window so that the rendering of it for checking can draw it. styles: where the
    // buttons' styles are found; done: true for the action, false for Cancel.
    private Border ConfirmFrame(FrameworkElement styles, string title, string message, string action, bool danger, FrameworkElement? subject, Action<bool> done, out Button cancel)
    {
        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        var heading = TextLine(title, 16, TextPrimary, FontWeights.SemiBold); heading.Margin = new Thickness(0, 0, 0, 10); panel.Children.Add(heading);
        if (subject is not null) { subject.Margin = new Thickness(0, 4, 0, 14); panel.Children.Add(subject); }
        var text = TextLine(message, 12.5, TextSecondary); text.TextWrapping = TextWrapping.Wrap; panel.Children.Add(text);
        cancel = ActionButton(Loc.T("取消", "Cancel"), () => done(false)); cancel.Style = (Style)styles.FindResource("SettingsOutlineButton"); cancel.IsCancel = true;
        var confirm = ActionButton(action, () => done(true)); confirm.Style = (Style)styles.FindResource(danger ? "SettingsDangerButton" : "SettingsPrimaryButton");
        AutomationProperties.SetAutomationId(confirm, "dialog.confirm");
        AutomationProperties.SetAutomationId(cancel, "dialog.cancel");
        foreach (var button in new[] { cancel, confirm }) { button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6); }
        confirm.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(cancel); buttons.Children.Add(confirm); panel.Children.Add(buttons);
        var frame = new Border { BorderThickness = new Thickness(1), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface");
        return frame;
    }
    private Button RemoveButton(string name, Action remove)
    {
        var button = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Width = 24, Height = 26, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
        cross.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        button.Content = cross;
        AutomationProperties.SetName(button, Loc.T("移除 ", "Remove ") + name);
        button.Click += (_, _) => remove();
        return button;
    }

    // The "Add app" button with its chevron, which opens a menu of apps.
    private Button AddAppButton(string name, Action<Button> open, string? label = null)
    {
        var add = new Button { Style = (Style)FindResource("SettingsOutlineButton"), VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = label ?? Loc.T("添加应用", "Add app"), VerticalAlignment = VerticalAlignment.Center });
        var chevron = Chevron(); chevron.Margin = new Thickness(6, 1, 0, -1); content.Children.Add(chevron);
        add.Content = content;
        AutomationProperties.SetName(add, name);
        add.Click += (_, _) => open(add);
        return add;
    }

    // One context's pick: the label, then a four-way segment — Follow and the three behaviours the global rules offer.

    private ContextMenu AppMenu(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        menu.Resources["MenuSurface"] = UI.Brush(_palette.Popup);
        // The highlighted item keeps the settings ink: the app's own (the dark panel menus') is near white, unreadable on a light hover.
        menu.Resources["MenuInk"] = menu.Resources["MenuInkHover"] = UI.Brush(_palette.Primary);
        menu.Resources["MenuEdge"] = UI.Brush(_palette.Border);
        menu.Resources["MenuHover"] = UI.Brush(_palette.Dark ? "#25252B" : "#E8E9EF");
        menu.Resources["MenuRule"] = UI.Brush(_palette.Divider);
        return menu;
    }

    // One app in the menu: its icon, its name and, lighter, its file or id.
    private static MenuItem AppMenuItem(string name, string detail, string path, Action add)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(AppIcon(path));
        line.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        if (detail.Length > 0 && !string.Equals(detail, name, StringComparison.OrdinalIgnoreCase))
            line.Children.Add(new TextBlock { Text = detail, Opacity = .55, FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var item = new MenuItem { Header = line, ToolTip = path.Length > 0 ? path : null };
        AutomationProperties.SetName(item, name);
        item.Click += (_, _) => add();
        return item;
    }


    private static FrameworkElement AppIcon(string path)
    {
        ProcessIcons.Prepare(path);
        return new Image { Source = ProcessIcons.For(path), Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    // The executable's description, as Task Manager names apps, or the process name when it has none.
    private static string AppName(string processName, string path)
    {
        if (path.Length == 0) return processName;
        if (AppDescriptions.TryGetValue(path, out var known)) return known.Length > 0 ? known : processName;
        string description = "";
        try
        {
            var text = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(text) && text.Length <= 40) description = text;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
        AppDescriptions[path] = description;
        return description.Length > 0 ? description : processName;
    }

    private static string FileName(string processName, string path)
        => path.Length > 0 ? System.IO.Path.GetFileName(path) : ScreenPolicy.NormalizeName(processName) + ".exe";
    private static void PointArrow(Button arrow, bool open)
    {
        if (arrow.Content is UIElement chevron) chevron.RenderTransform = new RotateTransform(open ? 0 : -90);
        AutomationProperties.SetItemStatus(arrow, open ? Loc.T("已展开", "Expanded") : Loc.T("已收起", "Collapsed"));
    }
    // The Windows 11 icon font's small chevron (ChevronDownSmall) is hinted like text and heavy enough beside a bold label.
    // Expandable rows, selectors, combo boxes and the panel's source button all use it.
    // Measured ink: the glyph's center sits at 0.4688 of its box, so it turns about that point, and the labels' glyphs sit
    // lower than their boxes, so it drops 1 DIP to meet them.
    internal static readonly Thickness ChevronDrop = new(0, 1, 0, -1);
    internal static TextBlock Chevron() => new()
    {
        Text = "", FontFamily = Fonts.Icon, FontSize = 12, Margin = ChevronDrop,
        RenderTransformOrigin = new Point(.5, .4688), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };
    // The chevron follows the button's foreground, so hover brightens it.
    private Button ChevronButton(string label, Action action)
    {
        var button = new Button { Content = Chevron(), Style = (Style)FindResource("SettingsGlyphButton"), Width = 18, Height = 28 };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
    // A bare icon whose stroke follows the button, so hover brightens the icon instead of filling a box.
    private Button GlyphButton(string data, double width, double height, string label, Action action)
    {
        var icon = Stroke(data, width, height, TextSecondary); icon.StrokeThickness = 1.3; icon.RenderTransformOrigin = new Point(0.5, 0.5);
        icon.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var button = new Button { Content = icon, Style = (Style)FindResource("SettingsGlyphButton"), ToolTip = label };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private void PlayerNote(string text, bool last = false)
    {
        var note = TextLine(text, 11, TextTertiary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 0, 0, last ? 28 : 8); Target.Children.Add(note);
    }

    private void AddBrowseItem(ContextMenu menu, string title, Action<string> chosen)
    {
        menu.Items.Add(new Separator());
        var browse = new MenuItem { Header = Loc.T("浏览可执行文件…", "Browse for an executable…") };
        browse.Click += (_, _) => { if (BrowseExecutable(title) is { } path) chosen(path); };
        menu.Items.Add(browse);
    }

    private string? BrowseExecutable(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = Loc.T("应用程序 (*.exe)|*.exe", "Applications (*.exe)|*.exe"),
            CheckFileExists = true
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
    private AppDrag? _appDrag;
    private readonly Dictionary<Border, long> _appRowMotionVersions = [];
    private long _appRowMotionVersion;
    // A drag in a list of rows of one height (the app list, the collapsed readings); Reordered saves the rows' new order.
    private sealed class AppDrag(Panel list, double height, Action<Panel> reordered, Border[] rows, Border row, Border handle, double grabOffset)
    {
        public Panel List { get; } = list;
        public double Height { get; } = height;
        public Action<Panel> Reordered { get; } = reordered;
        public Border[] Rows { get; } = rows;
        public Border Row { get; } = row;
        public Border Handle { get; } = handle;
        public double GrabOffset { get; } = grabOffset;
        public int From { get; } = Array.IndexOf(rows, row);
        public int Target { get; set; } = Array.IndexOf(rows, row);
    }

    private static TranslateTransform RowTransform(Border row) => (TranslateTransform)row.RenderTransform;
    private void SetRowOffset(Border row, double offset)
    {
        _appRowMotionVersions[row] = ++_appRowMotionVersion;
        var transform = RowTransform(row);
        transform.BeginAnimation(TranslateTransform.YProperty, null);
        transform.Y = offset;
    }

    private void AnimateRow(Border row, double target, Action? completed = null, bool animate = true)
    {
        var transform = RowTransform(row);
        double start = transform.Y;
        if (!animate || !Soft.Enabled || Math.Abs(start - target) < .1)
        {
            SetRowOffset(row, target);
            completed?.Invoke();
            return;
        }
        // A new WPF animation clock starts on the next render tick. Keep the
        // current position as the base value so neither that tick nor a rapid
        // direction change can briefly expose the destination position.
        SetRowOffset(row, start);
        long version = _appRowMotionVersions[row];
        // The monitor's glide between choices, whatever the panel's animation length (motion-review C5).
        var motion = new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(Soft.Choose))
        {
            EasingFunction = Soft.Out
        };
        motion.Completed += (_, _) =>
        {
            // Replaced clocks can still complete; they must not move a row
            // that has since been dragged, reversed or returned on cancellation.
            if (_appRowMotionVersions.GetValueOrDefault(row) != version) return;
            SetRowOffset(row, target); completed?.Invoke();
        };
        transform.BeginAnimation(TranslateTransform.YProperty, motion);
    }

    private static void ResetDragAppearance(Border row)
    {
        row.Background = Brushes.Transparent;
        Panel.SetZIndex(row, 0);
    }


    private sealed class GripHandle : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Thumb, () => AutomationProperties.GetName(this));
    }

    // The rows are the list's children with a Tag, each a Border holding a Grid that holds the handle. name: the row's, for the
    // handle's spoken name.
    private void AttachDrag(Border handle, string name, Func<Panel?> list, double height, Action<Panel> reordered, Action? starting = null)
    {
        AutomationProperties.SetName(handle, Loc.T($"{name}：拖动，或在本行按 Alt+↑/↓ 调整顺序", $"{name}: drag, or press Alt+Up/Down in its row, to reorder"));
        // Focusable so that pressing it commits a name being edited. Tab skips it: the keyboard moves a row from any control in it.
        handle.Focusable = true; KeyboardNavigation.SetIsTabStop(handle, false); handle.FocusVisualStyle = null;
        // WCAG 2.5.7, the keyboard's way to reorder (SW-03): with the focus anywhere in the row, Alt+Up or Alt+Down moves the row one
        // place, the two rows gliding as after a drag, and a screen reader hears where it went.
        void Move(int delta)
        {
            if (_appDrag is not null || list() is not { } rows || handle.Parent is not Grid { Parent: Border row }) return;
            var items = rows.Children.OfType<Border>().Where(b => b.Tag is not null).ToArray();
            int from = Array.IndexOf(items, row), to = from + delta;
            if (from < 0) return;
            if (to < 0 || to >= items.Length) { Announce(to < 0 ? Loc.T("已在最前", "Already first") : Loc.T("已在最后", "Already last")); return; }
            starting?.Invoke();
            RowFocus.Keep(row, handle);
            var other = items[to];
            rows.Children.Remove(row);
            rows.Children.Insert(rows.Children.IndexOf(other) + (delta > 0 ? 1 : 0), row);
            UpdateDividers(rows);
            SetRowOffset(row, -delta * height); AnimateRow(row, 0);
            SetRowOffset(other, delta * height); AnimateRow(other, 0);
            reordered(rows);
            Announce(Loc.T($"已移到第 {to + 1} 位，共 {items.Length} 项", $"Moved to position {to + 1} of {items.Length}"));
        }
        void Announce(string text)
        {
            if (Keyboard.FocusedElement is not UIElement focused) focused = handle;
            (UIElementAutomationPeer.FromElement(focused) ?? UIElementAutomationPeer.CreatePeerForElement(focused))?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text, "BrimDeck.Reorder");
        }
        bool listening = false;
        handle.Loaded += (_, _) =>
        {
            if (listening || handle.Parent is not Grid line) return;
            listening = true;
            line.PreviewKeyDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System || e.SystemKey is not (Key.Up or Key.Down)) return;
                Move(e.SystemKey == Key.Up ? -1 : 1); e.Handled = true;
            };
        };
        handle.MouseLeftButtonDown += (_, e) =>
        {
            if (list() is not { } rows || handle.Parent is not Grid { Parent: Border row }) return;
            handle.Focus(); // Commits any name being edited before beginning the drag.
            StartAppDrag(rows, height, reordered, starting, row, handle, e.GetPosition(rows).Y);
            e.Handled = true;
        };
        handle.MouseMove += (_, e) =>
        {
            if (_appDrag?.Handle != handle || !handle.IsMouseCaptured) return;
            UpdateAppDrag(e.GetPosition(_appDrag.List).Y);
        };
        handle.MouseLeftButtonUp += (_, e) =>
        {
            if (_appDrag?.Handle != handle) return;
            EndAppDrag(true); e.Handled = true;
        };
        handle.LostMouseCapture += (_, _) => { if (_appDrag?.Handle == handle) EndAppDrag(false); };
    }

    private void StartAppDrag(Panel list, double height, Action<Panel> reordered, Action? starting, Border row, Border handle, double pointerY)
    {
        EndAppDrag(false, false);
        starting?.Invoke();
        var rows = list.Children.OfType<Border>().Where(b => b.Tag is not null).ToArray();
        foreach (var item in rows) ResetDragAppearance(item);
        int from = Array.IndexOf(rows, row);
        if (from < 0) return;
        _appDrag = new AppDrag(list, height, reordered, rows, row, handle, pointerY - from * height - RowTransform(row).Y);
        // Keep the visual tree and mouse capture intact until release. Only transforms move during a drag.
        SetRowOffset(row, RowTransform(row).Y);
        row.Background = UI.Brush(Inset); row.CornerRadius = new CornerRadius(6); Panel.SetZIndex(row, 2);
        if (!handle.CaptureMouse()) EndAppDrag(false, false);
    }

    internal void UpdateAppDrag(double pointerY)
    {
        if (_appDrag is not { } drag) return;
        double top = Math.Clamp(pointerY - drag.GrabOffset, 0, (drag.Rows.Length - 1) * drag.Height);
        SetRowOffset(drag.Row, top - drag.From * drag.Height);
        int target = Math.Clamp((int)Math.Floor(top / drag.Height + .5), 0, drag.Rows.Length - 1);
        if (target == drag.Target) return;
        drag.Target = target;
        for (int i = 0; i < drag.Rows.Length; i++)
        {
            if (i == drag.From) continue;
            int slot = i;
            if (i > drag.From && i <= target) slot--;
            else if (i < drag.From && i >= target) slot++;
            AnimateRow(drag.Rows[i], (slot - i) * drag.Height);
        }
    }

    internal void EndAppDrag(bool commit, bool animate = true)
    {
        if (_appDrag is not { } drag) return;
        _appDrag = null;
        if (drag.Handle.IsMouseCaptured) drag.Handle.ReleaseMouseCapture();
        var list = drag.List;
        var positions = drag.Rows.Select((row, i) => (row, y: i * drag.Height + RowTransform(row).Y)).ToArray();
        bool changed = commit && drag.From != drag.Target;
        if (changed)
        {
            list.Children.Remove(drag.Row);
            list.Children.Insert(drag.Target, drag.Row);
            UpdateDividers(list);
        }
        foreach (var (row, y) in positions)
        {
            SetRowOffset(row, y - list.Children.IndexOf(row) * drag.Height);
            AnimateRow(row, 0, () => { if (_appDrag?.Row != row) ResetDragAppearance(row); }, animate);
        }
        if (changed) drag.Reordered(list);
    }
}
