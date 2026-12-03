using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Native;
namespace BrimDeck;
internal sealed partial class SettingsWindow
{
    // Whether the exception list is open. Kept while the page is rebuilt, so adding or removing an app leaves it as it was.
    private bool _exceptionsOpen;
    // Holds the row, so that adding or removing an app rebuilds the row alone; rebuilding the page makes the window flash.
    private Border? _exceptionsHost;
    // Height the open list last took. The slot keeps it while the row is open and reserves nothing while it is closed; it
    // is cleared when the list is rebuilt, the settings page is left, the window closes, or the row scrolls out of view.
    private double _exceptionsReservedHeight;
    // Executable descriptions read for the list and the menu, by path; the row is rebuilt on every change.


    // The apps that keep the panel's style while they cover the screen, as the last row of the window rules. The row opens
    // like the clock row: a click on the row or its arrow shows the apps, set in under the title. With no apps there is
    // nothing to open, so the arrow is left out. Adding from the running apps is the shortest path: the app that causes the
    // problem is usually in front of the user, and its executable name is not obvious.
    private FrameworkElement ExceptionsRow()
    {
        _exceptionsHost = new Border { Child = ExceptionsContent() };
        _settingsScroll.ScrollChanged -= ExceptionsScrollChanged;
        _settingsScroll.ScrollChanged += ExceptionsScrollChanged;
        return _exceptionsHost;
    }

    private void RefreshExceptions()
    {
        // The list is rebuilt whole, so the slot starts over: the reserved height belongs to the list that held it, and
        // after an app is removed the new list is shorter. It is re-measured once the rebuilt row is laid out.
        if (_exceptionsHost is null) return;
        _exceptionsReservedHeight = 0;
        _exceptionsHost.Child = ExceptionsContent();
    }

    // Leaves the reserved height when the row is fully above or below the page's scroll viewport.
    private void ExceptionsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_exceptionsReservedHeight <= 0 || _exceptionsHost is not { IsLoaded: true } host) return;
        try
        {
            var top = host.TransformToAncestor(_settingsScroll).Transform(new Point(0, 0)).Y;
            var bottom = top + host.ActualHeight;
            if (bottom < 0 || top > _settingsScroll.ViewportHeight) ClearExceptionsReservation();
        }
        catch (InvalidOperationException) { }
    }

    private void ClearExceptionsReservation()
    {
        if (_exceptionsReservedHeight <= 0 && !_exceptionsOpen) return;
        _exceptionsReservedHeight = 0;
        _exceptionsOpen = false;
        _settingsScroll.ScrollChanged -= ExceptionsScrollChanged;
        RefreshExceptions();
    }

    private FrameworkElement ExceptionsContent()
    {
        string title = Loc.T("应用程序规则", "App rules");
        var exceptions = S.FullscreenRules;
        // With no apps there is nothing open: a leftover open flag would expand the list the moment the first app is added.
        if (exceptions.Count == 0) _exceptionsOpen = false;
        var list = new StackPanel { Margin = new Thickness(20, 0, 0, 6) };
        foreach (var exception in exceptions)
        {
            list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            list.Children.Add(ExceptionRow(exception));
        }
        // The list's slot. While the row is open its minimum height is the height the list last took; a closed row reserves
        // nothing, so hiding the list leaves no blank block above the groups below it.
        var space = new Border { Child = list, MinHeight = 0 };
        var label = TextLine(title, 13, TextPrimary, FontWeights.SemiBold); label.VerticalAlignment = VerticalAlignment.Center;
        var info = HelpIcon(title, () => Loc.T("为单个应用分别指定三种情境下面板的行为；选“跟随全局”的情境沿用上面的三项设置。",
            "Chooses what the panel does in each of the three contexts for one app; a context left on Follow follows the three settings above."), 14);
        // Pointing at the icon shows the description; a click on it should not also open the row.
        info.MouseLeftButtonDown += (_, e) => e.Handled = true;
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new HelpHeading(label, info));
        Button? arrow = null;
        void CaptureHeight()
        {
            if (list.Visibility != Visibility.Visible) return;
            // The measurement is posted after the row is laid out, and the page may have rebuilt the list since (removing
            // an app). This closure's slot then belongs to a list that is no longer shown: measuring it would write that
            // list's height into the shared reservation and bring back the blank block for the new, shorter list.
            if (_exceptionsHost is not { } host || !host.IsAncestorOf(space)) return;
            // Measure the list on its own: with the reserved height still on the slot, ActualHeight would report that
            // height back and the reservation could never shrink after apps were removed.
            space.MinHeight = 0;
            space.UpdateLayout();
            if (space.ActualHeight > 0) _exceptionsReservedHeight = space.ActualHeight;
            space.MinHeight = _exceptionsReservedHeight;
        }
        void Show(bool open)
        {
            list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            space.MinHeight = open ? _exceptionsReservedHeight : 0;
            if (arrow is not null) PointArrow(arrow, open);
            if (open) Dispatcher.BeginInvoke(CaptureHeight, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        void Flip()
        {
            if (_exceptionsOpen) CaptureHeight();
            _exceptionsOpen = !_exceptionsOpen;
            Show(_exceptionsOpen);
        }
        if (exceptions.Count > 0)
        {
            arrow = ChevronButton(Loc.T("展开应用程序规则", "Show app rules"), Flip);
            arrow.Margin = new Thickness(2, 0, 0, 0);
            heading.Children.Add(arrow);
        }
        int n = exceptions.Count;
        var count = TextLine(n == 0 ? Loc.T("未添加", "None") : Loc.T($"{n} 个应用", n == 1 ? "1 app" : $"{n} apps"), 12, TextTertiary);
        count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(0, 0, 12, 0);
        var add = AddAppButton(Loc.T("添加应用程序规则", "Add an app rule"), ExceptionMenu);
        System.Windows.Automation.AutomationProperties.SetAutomationId(add, "settings.general.appRules");
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(count); controls.Children.Add(add);
        var header = new Grid { MinHeight = 44, Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(heading); Grid.SetColumn(controls, 1); header.Children.Add(controls);
        // The buttons handle their own clicks; a click anywhere else on the row opens or closes it, as the clock row does.
        header.MouseLeftButtonDown += (_, e) => { if (arrow is not null) Flip(); e.Handled = true; };
        Show(_exceptionsOpen && n > 0);
        var row = new StackPanel(); row.Children.Add(header); row.Children.Add(space); return row;
    }

    // One app under the row: its icon, the name its executable gives, the file name, and under them one behaviour pick
    // per context, each offering the global rules' three behaviours and a fourth choice that follows them.
    private FrameworkElement ExceptionRow(FullscreenRule rule)
    {
        string name = AppName(rule.Name, rule.Path);
        string key = ScreenPolicy.Key(rule);
        int At(DeckSettings settings) => settings.FullscreenRules.FindIndex(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase));
        var column = new StackPanel();
        var row = new Grid { MinHeight = 40, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (rule.Path.Length > 0) row.ToolTip = rule.Path;
        row.Children.Add(AppIcon(rule.Path));
        var labels = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        labels.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); labels.ColumnDefinitions.Add(new ColumnDefinition());
        var title = TextLine(name, 13, TextPrimary); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis;
        var file = TextLine(FileName(rule.Name, rule.Path), 11.5, TextTertiary);
        file.VerticalAlignment = VerticalAlignment.Center; file.Margin = new Thickness(8, 1, 0, 0); file.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(file, 1);
        labels.Children.Add(title); labels.Children.Add(file);
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        var remove = RemoveButton(name, () => { ChangeDev(s => s.FullscreenRules.RemoveAll(entry => string.Equals(ScreenPolicy.Key(entry), key, StringComparison.OrdinalIgnoreCase))); RefreshExceptions(); });
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);
        column.Children.Add(row);
        var picks = new StackPanel { Margin = new Thickness(26, 0, 0, 8) };
        picks.Children.Add(RulePick(name, Loc.T("窗口最大化时", "Maximized"), rule.Maximized,
            choice => ChangeDev(s => { var i = At(s); if (i >= 0) s.FullscreenRules[i] = s.FullscreenRules[i] with { Maximized = choice }; })));
        picks.Children.Add(RulePick(name, Loc.T("无边框全屏时", "Borderless full screen"), rule.Borderless,
            choice => ChangeDev(s => { var i = At(s); if (i >= 0) s.FullscreenRules[i] = s.FullscreenRules[i] with { Borderless = choice }; })));
        picks.Children.Add(RulePick(name, Loc.T("独占全屏时", "Exclusive full screen"), rule.Exclusive,
            choice => ChangeDev(s => { var i = At(s); if (i >= 0) s.FullscreenRules[i] = s.FullscreenRules[i] with { Exclusive = choice }; })));
        column.Children.Add(picks);
        return column;
    }

    // The cross at the end of an app's line that takes the app off its list.
    private FrameworkElement RulePick(string app, string title, WindowBehavior? selected, Action<WindowBehavior?> changed)
    {
        var options = new UniformGrid { Columns = 4, Width = 428 };
        foreach (var choice in new (WindowBehavior? Value, string Label)[]
        {
            (null, Loc.T("跟随全局", "Follow")), (WindowBehavior.Normal, BehaviorName(WindowBehavior.Normal)),
            (WindowBehavior.Line, BehaviorName(WindowBehavior.Line)), (WindowBehavior.Hide, BehaviorName(WindowBehavior.Hide))
        })
        {
            var option = new RadioButton { Content = choice.Label, Style = (Style)FindResource("SettingsSegment"), GroupName = "Rule" + app + title, IsChecked = selected == choice.Value };
            AutomationProperties.SetName(option, app + " · " + title + " · " + choice.Label);
            WindowBehavior? picked = choice.Value;
            option.Checked += (_, _) => changed(picked);
            options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options));
    }

    private void ExceptionMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = RunningApps.WithWindows()
            .Where(app => !S.FullscreenRules.Any(exception => ScreenPolicy.Matches(exception, app.Name, app.Path)))
            .Select(app => (App: app, Name: AppName(app.Name, app.Path)))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var (app, name) in apps)
            menu.Items.Add(AppMenuItem(name, FileName(app.Name, app.Path), app.Path, () => AddException(new FullscreenRule(app.Name, app.Path)
                { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal })));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("没有可添加的应用", "No apps to add"), IsEnabled = false });
        AddBrowseItem(menu, Loc.T("选择要豁免的应用", "Choose an app to exempt"), path => AddException(new FullscreenRule(System.IO.Path.GetFileNameWithoutExtension(path), path)
            { Maximized = WindowBehavior.Normal, Borderless = WindowBehavior.Normal, Exclusive = WindowBehavior.Normal }));
        menu.IsOpen = true;
    }

    private void AddException(FullscreenRule rule)
    {
        ChangeDev(s => s.FullscreenRules.Add(rule));
        RefreshExceptions();
    }

}
