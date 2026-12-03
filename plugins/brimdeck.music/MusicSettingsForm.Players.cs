using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Native;
using Microsoft.Win32;
namespace BrimDeck.Music;
public sealed partial class MusicPlugin
{
    private sealed partial class MusicSettingsForm
    {
    private void Players()
    {
        SectionTitle(Loc.T("播放来源", "Playback sources"));
        Group(IgnoredAppsRow());
        SectionTitle(Loc.T("网易云音乐", "NetEase Cloud Music"));
        // Without full control NetEase is controlled through its system media session, an option in its own settings.
        PlayerNote(Loc.T("在网易云音乐“设置 › 系统”中打开“开启 SMTC”，即可控制播放。",
            "Turn on \"开启 SMTC\" in NetEase Cloud Music's 设置 › 系统 to control playback."));
        Group(Toggle(Loc.T("始终显示“启用完整控制”按钮", "Always show \"Enable full control\""), S.NeteaseFullControlEntry, v => Change(s => s.NeteaseFullControlEntry = v), S.MusicPage,
            Loc.T("在音乐页面右上角的来源菜单末尾固定显示“网易云音乐 · 完整控制”，以便随时启用完整控制。启用完整控制后，可以在面板中拖动网易云音乐的播放进度、切换播放模式，以及喜欢或取消喜欢当前歌曲。",
                "Keeps \"NetEase Cloud Music · Full control\" at the end of the source menu at the top right of the music page, so full control can be enabled at any time. With full control, NetEase Cloud Music's playback position can be dragged in the panel, its playback mode switched, and the current song liked or unliked.")),
            Toggle(Loc.T("启动后自动启用完整控制", "Enable full control when it starts"), S.NeteaseAutoFullControl, NeteaseAutoFullControl, S.MusicPage,
                Loc.T("网易云音乐以普通方式启动后，BrimDeck 会自动将它重启一次，改为完整控制，通常需要几秒钟。",
                    "When NetEase Cloud Music is started the normal way, BrimDeck restarts it once with full control, which usually takes a few seconds.")),
            NeteaseSwitch());
        SectionTitle(Loc.T("酷狗音乐", "KuGou Music"));
        // Without full control KuGou is seen only through its system media session, an option in KuGou's own settings.
        PlayerNote(Loc.T("在酷狗“设置 › 常规设置 › 播放”中勾选“支持系统播放控件，如锁屏界面”，即可显示曲目并控制播放。",
            "Check \"支持系统播放控件，如锁屏界面\" in KuGou's 设置 › 常规设置 › 播放 to show the track and control playback."));
        Group(KugouSwitch());
        SectionTitle("Apple Music");
        Group(Toggle(Loc.T("始终启用完整控制", "Always enable full control"), S.AppleMusicFullControl, v => Change(s => s.AppleMusicFullControl = v), S.MusicPage,
            Loc.T("BrimDeck 启动后自动启用 Apple Music 的完整控制。", "Enables full control of Apple Music when BrimDeck starts.")));
        // QQ Music is read through its own pipe; it has nothing to set.
        SectionTitle(Loc.T("QQ 音乐", "QQ Music"));
        PlayerNote(Loc.T("无需任何设置。", "Needs no setup."), last: true);
        // Soda Music reports its playback to the system media session by itself; it has nothing to set.
        SectionTitle(Loc.T("汽水音乐", "Soda Music"));
        PlayerNote(Loc.T("无需任何设置。", "Needs no setup."), last: true);
    }
    // Whether the ignored apps are shown under their row, kept while the row is rebuilt after an app is added or removed.
    private bool _ignoredOpen;
    // Holds the row, so that adding or removing an app rebuilds the row alone, as the app rules row does.
    private Border? _ignoredHost;

    // The applications whose playback the panel leaves out. The menu offers the apps that report playback now, and any
    // executable. An executable is added under its file name, the id most players report; a player that reports an id of
    // its own choosing is matched only while it plays and can be added from the menu then.
    private FrameworkElement IgnoredAppsRow() => _ignoredHost = new Border { Child = IgnoredAppsContent() };
    private void RefreshIgnoredApps() { if (_ignoredHost is not null) _ignoredHost.Child = IgnoredAppsContent(); }

    private FrameworkElement IgnoredAppsContent() => AppListRow(Loc.T("忽略的应用", "Ignored apps"),
        () => Loc.T("被忽略的应用播放时，面板不显示它的歌曲，来源菜单中也不列出它。“添加应用”列出正在播放或已暂停的应用，也可以浏览可执行文件。忽略浏览器会忽略其中所有网页的播放。",
            "While an ignored app plays, the panel does not show its songs and the source menu leaves it out. \"Add app\" lists the apps that are playing or paused, or browse for an executable. Ignoring a browser ignores playback in all its pages."),
        Loc.T("展开忽略的应用", "Show ignored apps"), Loc.T("添加要忽略的应用", "Add an app to ignore"),
        [.. S.IgnoredMediaApps.Select(IgnoredAppLine)], IgnoredAppMenu, _ignoredOpen, open => _ignoredOpen = open);

    private FrameworkElement IgnoredAppLine(IgnoredMediaApp app)
    {
        string name = app.Name.Length > 0 ? app.Name : app.AppId;
        return AppLine(name, IgnoredAppDetail(app), app.Path, app.Path.Length > 0 ? app.Path : app.AppId, () =>
        {
            Change(s => s.IgnoredMediaApps.RemoveAll(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase)));
            RefreshIgnoredApps();
        });
    }

    // The executable's file name when it is known, otherwise the id the app's media session reports.
    private static string IgnoredAppDetail(IgnoredMediaApp app) => app.Path.Length > 0 ? System.IO.Path.GetFileName(app.Path) : app.AppId;

    private void IgnoredAppMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = DetectedApps()
            .Where(app => !S.IgnoredMediaApps.Any(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var app in apps)
            menu.Items.Add(AppMenuItem(app.Name, IgnoredAppDetail(app), app.Path, () =>
            {
                Change(s => s.IgnoredMediaApps.Add(app));
                RefreshIgnoredApps();
            }));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("没有正在播放的应用", "No app is playing"), IsEnabled = false });
        AddBrowseItem(menu, Loc.T("选择要忽略的应用", "Choose an app to ignore"), path =>
        {
            var app = new IgnoredMediaApp(System.IO.Path.GetFileName(path), AppName(System.IO.Path.GetFileNameWithoutExtension(path), path), path);
            if (S.IgnoredMediaApps.Any(entry => string.Equals(entry.AppId, app.AppId, StringComparison.OrdinalIgnoreCase))) return;
            Change(s => s.IgnoredMediaApps.Add(app));
            RefreshIgnoredApps();
        });
        menu.IsOpen = true;
    }

    // A line of small text between a player's title and its settings; last: the player has no settings, so the line ends the
    // section with a group's spacing.
    private void PlayerNote(string text, bool last = false)
    {
        var note = TextLine(text, 11, TextTertiary);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 0, 0, last ? 28 : 8); _content.Children.Add(note);
    }
    private FrameworkElement AppListRow(string title, Func<string> help, string showName, string addName, IReadOnlyList<FrameworkElement> lines,
        Action<Button> menu, bool open, Action<bool> opened, bool enabled = true)
    {
        if (lines.Count == 0) { open = false; opened(false); }
        var list = new StackPanel { Margin = new Thickness(20, 0, 0, 6) };
        foreach (var line in lines)
        {
            list.Children.Add(new Border { Height = 1, Background = MusicControlUi.Brush(new MusicControlPalette(Controls.IsDark).RowDivider) });
            list.Children.Add(line);
        }
        var label = TextLine(title, 13, TextPrimary, FontWeights.SemiBold); label.VerticalAlignment = VerticalAlignment.Center;
        var info = HelpIcon(title, help, 14);
        info.MouseLeftButtonDown += (_, e) => e.Handled = true;
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new HelpHeading(label, info));
        Button? arrow = null;
        void Show(bool shown)
        {
            list.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (arrow is not null) PointArrow(arrow, shown);
        }
        void Flip() { open = !open; opened(open); Show(open); }
        if (lines.Count > 0)
        {
            arrow = ChevronButton(showName, Flip);
            arrow.Margin = new Thickness(2, 0, 0, 0);
            heading.Children.Add(arrow);
        }
        int n = lines.Count;
        var count = TextLine(n == 0 ? Loc.T("未添加", "None") : Loc.T($"{n} 个应用", n == 1 ? "1 app" : $"{n} apps"), 12, TextTertiary);
        count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(0, 0, 12, 0);
        var add = AddAppButton(addName, menu);
        add.IsEnabled = enabled;
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(count); controls.Children.Add(add);
        var header = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(heading); Grid.SetColumn(controls, 1); header.Children.Add(controls);
        header.MouseLeftButtonDown += (_, e) => { if (arrow is not null) Flip(); e.Handled = true; };
        Show(open);
        var row = new StackPanel(); row.Children.Add(header); row.Children.Add(list); return row;
    }

    // One listed app: its icon, its name, lighter its file or id, and the cross that takes it off the list.
    private FrameworkElement AppLine(string name, string detail, string path, string tip, Action remove)
    {
        var row = new Grid { MinHeight = 40, Background = Brushes.Transparent, ToolTip = tip.Length > 0 ? tip : null };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(AppIcon(path));
        var labels = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        labels.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); labels.ColumnDefinitions.Add(new ColumnDefinition());
        var title = TextLine(name, 13, TextPrimary); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis;
        labels.Children.Add(title);
        if (detail.Length > 0 && !string.Equals(detail, name, StringComparison.OrdinalIgnoreCase))
        {
            var file = TextLine(detail, 11.5, TextTertiary);
            file.VerticalAlignment = VerticalAlignment.Center; file.Margin = new Thickness(8, 1, 0, 0); file.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(file, 1); labels.Children.Add(file);
        }
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        var cross = RemoveButton(name, remove);
        Grid.SetColumn(cross, 2); row.Children.Add(cross);
        return row;
    }

    // The menu's last entry, after a separator: choose an executable that is not running.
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
        return dialog.ShowDialog(Window.GetWindow(_content)) == true ? dialog.FileName : null;
    }
    private Button RemoveButton(string name, Action remove)
    {
        var button = new Button { Style = Controls.Style("SettingsGlyphButton"), Width = 24, Height = 26, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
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
        var add = new Button { Style = Controls.Style("SettingsOutlineButton"), VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = label ?? Loc.T("添加应用", "Add app"), VerticalAlignment = VerticalAlignment.Center });
        var chevron = Chevron(); chevron.Margin = new Thickness(6, 1, 0, -1); content.Children.Add(chevron);
        add.Content = content;
        AutomationProperties.SetName(add, name);
        add.Click += (_, _) => open(add);
        return add;
    }

    private ContextMenu AppMenu(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        menu.Resources["MenuSurface"] = MusicControlUi.Brush(new MusicControlPalette(Controls.IsDark).Popup);
        // The highlighted item keeps the settings ink: the app's own (the dark panel menus') is near white, unreadable on a light hover.
        menu.Resources["MenuInk"] = menu.Resources["MenuInkHover"] = MusicControlUi.Brush(new MusicControlPalette(Controls.IsDark).Primary);
        menu.Resources["MenuEdge"] = MusicControlUi.Brush(new MusicControlPalette(Controls.IsDark).Border);
        menu.Resources["MenuHover"] = MusicControlUi.Brush(new MusicControlPalette(Controls.IsDark).Dark ? "#25252B" : "#E8E9EF");
        menu.Resources["MenuRule"] = MusicControlUi.Brush(new MusicControlPalette(Controls.IsDark).Divider);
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


        private string TextPrimary => new MusicControlPalette(Controls.IsDark).Primary;
        private string TextSecondary => new MusicControlPalette(Controls.IsDark).Secondary;
        private string TextTertiary => new MusicControlPalette(Controls.IsDark).Tertiary;
        private static readonly Dictionary<string,string> AppDescriptions = new(StringComparer.OrdinalIgnoreCase);
        private static TextBlock TextLine(string text,double size,string color,FontWeight? weight=null) { var line=MusicControlUi.Line(text,size,color);if(weight is {} w)line.FontWeight=w;return line; }
        private FrameworkElement HelpIcon(string title,Func<string> help,double size) => Controls.HelpMark(title,help(),size);
        private static TextBlock Chevron() => new() {Text="\uE96E", FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=12,Margin=new Thickness(0,1,0,-1),RenderTransformOrigin=new Point(.5,.4688),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        private Button ChevronButton(string title,Action action) {var button=new Button {Content=Chevron(),Style=Controls.Style("SettingsGlyphButton"),Width=18,Height=28};AutomationProperties.SetName(button,title);button.Click+=(_,_)=>action();return button;}
        private static void PointArrow(Button button,bool open) {if(button.Content is UIElement glyph)glyph.RenderTransform=new RotateTransform(open?0:-90);AutomationProperties.SetItemStatus(button,open?Loc.T("已展开","Expanded"):Loc.T("已收起","Collapsed"));}
        private static System.Windows.Shapes.Path Stroke(string path,double width,double height,string color) => new() {Data=Geometry.Parse(path),Width=width,Height=height,Stretch=Stretch.Fill,Stroke=MusicControlUi.Brush(color),StrokeThickness=1.3,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        private IReadOnlyList<IgnoredMediaApp> DetectedApps() => owner.AvailableSessions().DistinctBy(source=>source.Owner.AppId,StringComparer.OrdinalIgnoreCase).Select(source=>new IgnoredMediaApp(source.Owner.AppId,source.Track.Source)).ToArray();
    }
}
