// Core General presentation restored from upstream/dev 6b1be599.
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using BrimDeck.Core;
namespace BrimDeck;
internal sealed partial class SettingsWindow
{
    private void ChangeDev(Action<DeckSettings> edit) { var settings=S.Copy(); edit(settings); _app.UpdateSettings(settings); }
    private void RebuildTheme() => Refresh(true);
    public static string BehaviorName(WindowBehavior behavior) => behavior switch { WindowBehavior.Normal => Loc.T("保持原有样式", "Keep style"), WindowBehavior.PassThrough => Loc.T("开启鼠标穿透", "Pass-through"), WindowBehavior.Line => Loc.T("显示为指示条", "Indicator"), _ => Loc.T("隐藏", "Hide") };
    private void General()
    {
        var exit = ActionButton(Loc.T("退出", "Exit"), _app.ExitApplication);
        AutomationProperties.SetAutomationId(exit, "settings.exit");
        SectionTitle(Loc.T("启动与资源占用", "Startup and resources")); Group(Toggle(Loc.T("开机自启动", "Start with Windows"),S.LaunchAtStartup,value =>
        {
            try { _app.SetLaunchAtStartup(value); }
            catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { SaveStatus(Loc.T("无法设置自启动：", "Could not change the startup setting: ")+ex.Message,true); ShowPage(0); }
        }, automationId: nameof(S.LaunchAtStartup)),
            Toggle(Loc.T("显示托盘图标", "Show tray icon"), S.ShowTrayIcon, value => ChangeDev(s => s.ShowTrayIcon = value),
                help: Loc.T("关闭后，再次打开 BrimDeck 即可显示隐藏的面板并打开设置。",
                    "When off, open BrimDeck again to show hidden panels and open the settings."), automationId: nameof(S.ShowTrayIcon)),
            Row(Loc.T("资源占用", "Resource use"), SegmentBorder(MemoryModes()), help: () => Loc.T(
                "省资源：收起后很快回收暂时不用的内存，并在空闲期间持续回收，占用最少；再次使用时需要重新读取，部分操作可能稍有卡顿。\n平衡：几分钟没有使用后回收不用的内存，兼顾占用与流畅。\n流畅：收起后不回收内存，常用的数据保留更久，展开和切换页面更流畅，占用较多。\n在设置中关闭的页面，其占用的资源会在一段时间后释放。",
                "Saver: frees memory not in use soon after the panel closes and keeps freeing it while idle, using the least. It is read again when needed, so some actions may stutter slightly.\nBalanced: frees unused memory after a few minutes without use, balancing resource use and smoothness.\nSmooth: frees no memory after the panel closes and keeps frequently used data longer, so opening the panel and switching pages feel smoother, using more resources.\nThe resources of a page switched off in the settings are released a while later.")),
            Row(Loc.T("退出 BrimDeck", "Exit BrimDeck"), exit));
        SectionTitle(Loc.T("外观与语言", "Appearance and language"));
        var themes = new UniformGrid { Columns=3,Width=292 };
        AutomationProperties.SetAutomationId(themes, nameof(S.Theme));
        foreach(var theme in Enum.GetValues<SettingsTheme>())
        {
            string name=theme switch { SettingsTheme.System=>Loc.T("跟随系统", "System"),SettingsTheme.Light=>Loc.T("浅色", "Light"),_=>Loc.T("深色", "Dark") };
            var choice=new RadioButton { Style=(Style)FindResource("SettingsSegment"),Content=name,IsChecked=S.Theme==theme,GroupName="Theme" };
            AutomationProperties.SetName(choice,name); choice.Checked+=(_,_)=> { ChangeDev(s=>s.Theme=theme); RebuildTheme(); }; themes.Children.Add(choice);
        }
        // Each language is named in itself. Choosing one rebuilds the window in it, as a theme change does.
        (string Value, string Name)[] languages = [(Loc.Chinese, "简体中文"), (Loc.English, "English")];
        var language = new ComboBox { Width=150,Style=(Style)FindResource("SettingsCombo"),ItemsSource=languages.Select(l=>l.Name).ToList(),
            SelectedIndex=Math.Max(0,Array.FindIndex(languages,l=>l.Value==S.Language)) };
        AutomationProperties.SetName(language,Loc.T("语言", "Language")); AutomationProperties.SetAutomationId(language,"language"); PopupMotion.Attach(language);
        language.SelectionChanged+=(_,_)=>
        {
            if(language.SelectedIndex<0||languages[language.SelectedIndex].Value==S.Language) return;
            var value=languages[language.SelectedIndex].Value; ChangeDev(s=>s.Language=value); RebuildTheme();
        };
        // The scale BrimDeck is drawn at, collapsed and expanded alike (PanelScales); sizes set elsewhere are before it.
        var scales = PanelScales.Choices;
        var scale = new ComboBox { Width=150,Style=(Style)FindResource("SettingsCombo"),ItemsSource=scales.Select(value=>value+"%").ToList(),
            SelectedIndex=Math.Max(0,scales.ToList().IndexOf(PanelScales.Fit(S.PanelScale))) };
        AutomationProperties.SetAutomationId(scale, nameof(S.PanelScale));
        AutomationProperties.SetName(scale,Loc.T("缩放", "Scale")); PopupMotion.Attach(scale);
        scale.SelectionChanged+=(_,_)=> { if(scale.SelectedIndex>=0) { var value=scales[scale.SelectedIndex]; ChangeDev(s=>s.PanelScale=value); } };
        // The surface's transparency (DeckSettings.SurfaceTransparency).
        var transparency = SliderRow(Loc.T("背景透明度", "Background transparency"), S.SurfaceTransparency, 0, DeckSettings.MaxSurfaceTransparency, 5, "%",
            value => ChangeDev(s => s.SurfaceTransparency = (int)value), automationId: nameof(S.SurfaceTransparency));
        // The interface font (UiFonts, Fonts): "Default" keeps the app's own fonts. The installed families are listed when the list is
        // opened and not before, and the choice reaches every window at once (Fonts.Use) without a restart; this window is built again,
        // in the chosen font only when the switch below asks for it (DeckSettings.SettingsFollowsFont). The font row and the switch are
        // always in the app's own fonts (Fonts.Plain), so a font that is hard to read can be changed back from here.
        var fontDefault = Loc.T("默认", "Default");
        List<string> fontNames = S.UiFont.Length > 0 ? [fontDefault, S.UiFont] : [fontDefault];
        bool fontListed = false, fontFilling = false;
        var font = new ComboBox { Width=150,Style=(Style)FindResource("SettingsCombo"),ItemsSource=fontNames,SelectedIndex=S.UiFont.Length > 0 ? 1 : 0,MaxDropDownHeight=320,IsTextSearchEnabled=true,
            FontFamily=Fonts.PlainOf(UiFontRole.Panel) };
        AutomationProperties.SetName(font,Loc.T("界面字体", "Interface font")); AutomationProperties.SetAutomationId(font,"interface-font"); PopupMotion.Attach(font);
        font.DropDownOpened+=(_,_)=>
        {
            if(fontListed) return;
            fontListed=true; fontFilling=true;
            var installed=Fonts.Installed(); var current=S.UiFont;
            List<string> all=[fontDefault]; if(current.Length>0&&!installed.Contains(current,StringComparer.OrdinalIgnoreCase)) all.Add(current);
            all.AddRange(installed);
            font.ItemsSource=all; font.SelectedIndex=current.Length==0?0:Math.Max(0,all.FindIndex(n=>string.Equals(n,current,StringComparison.OrdinalIgnoreCase)));
            fontFilling=false;
        };
        font.SelectionChanged+=(_,_)=>
        {
            if(fontFilling||font.SelectedItem is not string chosen) return;
            var value=font.SelectedIndex==0?"":chosen; if(value==S.UiFont) return;
            ChangeDev(s=>s.UiFont=value); RebuildTheme();
        };
        var fontSample = new TextBlock { Text=Loc.T("字体预览 Aa Bb 0123 中英文混排", "Font preview Aa Bb 0123 mixed text"),TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=260,
            FontFamily=Fonts.Sample(S.UiFont),FontSize=13,Foreground=UI.Brush(TextPrimary),VerticalAlignment=VerticalAlignment.Center };
        FrameworkElement fontRow, followRow;
        using (Fonts.Plain())
        {
            fontRow = Row(Loc.T("界面字体", "Interface font"),font,help: () => Loc.T("选择界面文字使用的字体，立即生效。图标、等宽的脚本编辑器和时钟的自带字体样式不受影响；字体缺失时会回到默认字体。",
                "Choose the font the interface text is drawn in; it applies at once. Icons, the monospaced script editor and the clock styles that ship their own fonts are not affected; a missing font falls back to the default one."));
            followRow = Toggle(Loc.T("字体应用到设置窗口", "Apply font to settings window"), S.SettingsFollowsFont,
                on => { ChangeDev(s => s.SettingsFollowsFont = on); RebuildTheme(); }, automationId: nameof(S.SettingsFollowsFont));
        }
        Group(Row(Loc.T("主题", "Theme"),SegmentBorder(themes)),Row(Loc.T("语言", "Language"),language),Row(Loc.T("缩放", "Scale"),scale),transparency,
            fontRow,followRow,Row(Loc.T("字体预览", "Font preview"),fontSample));
        Interaction(); WindowRules();
    }

    private void Interaction()
    {
        SectionTitle(Loc.T("悬停与动画", "Hover and animation"));
        // motion-review F20: the length covers the panel's changes of shape: expanding and collapsing, and the collapsed surface's
        // width, style and edge, the swell on start and the shrink on exit. Page switches, hover and press feedback keep their own pace.
        var duration = SliderRow(Loc.T("动画时长", "Animation duration"), S.AnimationDuration, 100, 1000, 20, Loc.T("毫秒", "ms"), value => ChangeDev(s => s.AnimationDuration = (int)value),
            Loc.T("展开、收起以及收起时外形变化的时长。",
                "How long expanding, collapsing and changes of the collapsed shape take."), automationId: nameof(S.AnimationDuration));
        var openDelay = SliderRow(Loc.T("展开延迟", "Expand delay"), S.OpenDelay, 0, 2000, 50, Loc.T("毫秒", "ms"), value => ChangeDev(s => s.OpenDelay = (int)value),
            Loc.T("鼠标悬停在 BrimDeck 的收起面板或指示条上多久后，开始展开。0 毫秒表示立即开始展开。",
                "How long the pointer rests on BrimDeck's collapsed panel or indicator before it starts to expand. 0 ms expands immediately."), automationId: nameof(S.OpenDelay));
        static void Enable(Grid row, bool enabled)
        {
            foreach (var control in row.Children.OfType<FrameworkElement>().Where(control => Grid.GetColumn(control) > 0)) control.IsEnabled = enabled;
            // The whole row reads as off (SW-12): the title and the number box fade as the slider does (its own 0.35).
            foreach (var part in row.Children.OfType<FrameworkElement>().Where(control => control is not Slider)) part.Opacity = enabled ? 1 : .4;
        }
        Enable(duration, S.Animations);
        Enable(openDelay, !S.ClickToExpand);
        Group(ExpandWayRow(click => Enable(openDelay, !click)), openDelay,
            SliderRow(Loc.T("收起延迟", "Collapse delay"), S.CloseDelay, 0, 2000, 50, Loc.T("毫秒", "ms"), value => ChangeDev(s => s.CloseDelay = (int)value),
                Loc.T("鼠标离开 BrimDeck 的展开面板范围多久后，开始收起。0 毫秒表示立即开始收起。",
                    "How long after the pointer leaves BrimDeck's expanded panel it starts to collapse. 0 ms collapses immediately."), automationId: nameof(S.CloseDelay)),
            Toggle(Loc.T("启用动画", "Animations"), S.Animations, value => { ChangeDev(s => s.Animations = value); Enable(duration, value); }, help:
                Loc.T("控制面板展开收起、页面切换、悬停与按压反馈等全部动画。关闭，或 Windows 关闭了动画效果、使用高对比度时，界面不再有动画。",
                    "Switches all animation on or off: the panel expanding and collapsing, page changes, hover and press feedback. With it off, or when Windows has animation effects off or uses high contrast, nothing animates."), automationId: nameof(S.Animations)), duration);
    }

    private void WindowRules()
    {
        SectionTitle(Loc.T("窗口行为", "Window behavior"));
        // The window rules apply whether or not the panel is kept above other windows; Force on top only concerns a panel above
        // them, so it leaves with the switch.
        var rules = new StackPanel();
        foreach (var row in new[]
        {
            BehaviorRow(nameof(S.Maximized), Loc.T("有窗口最大化时", "When a window is maximized"), S.Maximized, value => ChangeDev(s => s.Maximized = value)),
            BehaviorRow(nameof(S.Borderless), Loc.T("有应用处于无边框全屏时", "When an app is in borderless full screen"), S.Borderless, value => ChangeDev(s => s.Borderless = value)),
            BehaviorRow(nameof(S.Exclusive), Loc.T("有应用处于独占全屏时", "When an app is in exclusive full screen"), S.Exclusive, value => ChangeDev(s => s.Exclusive = value)),
            BehaviorRow(nameof(S.Occupied), Loc.T("有窗口与 BrimDeck 重叠时", "When a window overlaps BrimDeck"), S.Occupied, value => ChangeDev(s => s.Occupied = value),
                Loc.T("BrimDeck 收起时，有窗口移到它所在的位置就生效，移开后恢复。最大化和全屏窗口按上面的规则处理。",
                    "Applies when a window is moved onto the collapsed BrimDeck, and ends when it is moved away. Maximized and full-screen windows follow the rules above.")),
            Toggle(Loc.T("同时检测后方窗口", "Also check windows behind"), S.BackgroundWindows, value => ChangeDev(s => s.BackgroundWindows = value),
                help: Loc.T("开启后，正在使用的窗口后方有窗口最大化、无边框全屏或与收起的 BrimDeck 重叠时，也按上面对应的规则处理。关闭后只检测正在使用的窗口。",
                    "When on, a window behind the window you are using that is maximized, in borderless full screen or overlapping the collapsed BrimDeck also follows the matching rule above. When off, only the window you are using is checked."), automationId: nameof(S.BackgroundWindows)),
            ExceptionsRow()
        })
        {
            rules.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            rules.Children.Add(row);
        }
        var keep = new StackPanel { Visibility = S.AlwaysOnTop ? Visibility.Visible : Visibility.Collapsed };
        var onTop = Toggle(Loc.T("显示在其他窗口上方", "Keep above other windows"), S.AlwaysOnTop, value =>
        {
            if (S.AlwaysOnTop != value) ChangeDev(s => s.AlwaysOnTop = value);
            keep.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }, help: Loc.T("关闭后，面板像普通窗口一样会被其他窗口遮挡，展开时显示在最前面，显示桌面时仍然可见。下面的规则仍然生效：选择“保持原有样式”时面板被遮挡，选择“显示为指示条”时指示条显示在该窗口上方。",
            "When off, other windows can cover the panel like any window. It comes to the front when it expands and stays visible when you show the desktop. The rules below still apply: with Keep style the panel is covered, with As indicator the indicator shows above that window."), automationId: nameof(S.AlwaysOnTop));
        var behavior = new StackPanel();
        behavior.Children.Add(onTop); behavior.Children.Add(rules);
        Group(behavior);
        SectionTitle(Loc.T("兼容性", "Compatibility"));
        var raise = ActionButton(Loc.T("立即置顶", "Raise now"), () =>
        {
            foreach (var deck in _app.Windows.OfType<RegisteredPanelWindow>().ToList()) Native.WindowsHost.RaiseOnce(deck, S.AlwaysOnTop);
        });
        raise.BorderBrush = UI.Brush(_palette.Border);
        AutomationProperties.SetAutomationId(raise, "settings.raiseOnce");
        raise.Background = UI.Brush(_palette.Input);
        keep.Children.Add(Toggle(Loc.T("强制置顶", "Force on top"), S.ForceTopmost, value => ChangeDev(s => s.ForceTopmost = value), help:
            Loc.T("开启后，面板被其他置顶窗口遮住时仍显示在最上方，可以正常操作。其他应用的菜单除外。",
                "When on, the panel stays above other always-on-top windows and works as usual. Menus from other apps are excepted."), automationId: nameof(S.ForceTopmost)));
        keep.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
        var topRows = new StackPanel();
        topRows.Children.Add(keep);
        topRows.Children.Add(Row(Loc.T("单次置顶", "Raise once"), raise, help: () => Loc.T("每次点击仅置顶一次。若面板再次被其他窗口遮挡，需要重新点击。",
            "Each click raises the panel once. If another window covers it again, click again.")));
        Group(topRows,
            ClickThroughRows(),
            Toggle(Loc.T("允许录制软件捕获窗口", "Allow window capture"), S.WindowCapture, value => ChangeDev(s => s.WindowCapture = value), help:
                Loc.T("开启后，OBS 等录制软件可以用“窗口采集”单独捕获面板，同时面板会出现在 Alt + Tab 的窗口列表中。",
                    "When on, OBS and other recording apps can capture the panel on its own with window capture. The panel also appears in the Alt+Tab list."), automationId: nameof(S.WindowCapture)),
            Toggle(Loc.T("兼容 NVIDIA 显示模式切换", "NVIDIA display mode switching"), S.AvoidDirect3D9, value => ChangeDev(s => s.AvoidDirect3D9 = value), help:
                Loc.T("开启后，BrimDeck 不再阻止 NVIDIA Advanced Optimus 切换内屏的显示模式，但可能增加 CPU 和内存占用。重新启动 BrimDeck 后生效。",
                    "When on, BrimDeck no longer blocks NVIDIA Advanced Optimus from switching the built-in display's mode, but CPU and memory usage may increase. Takes effect after BrimDeck restarts."), automationId: nameof(S.AvoidDirect3D9)));
    }

    private UniformGrid MemoryModes()
    {
        var modes = new UniformGrid { Columns = 3, Width = 240 };
        AutomationProperties.SetAutomationId(modes, nameof(S.MemoryMode));
        foreach (var mode in new[] { MemoryMode.Saver, MemoryMode.Balanced, MemoryMode.Smooth })
        {
            string name = mode switch { MemoryMode.Saver => Loc.T("省资源", "Saver"), MemoryMode.Smooth => Loc.T("流畅", "Smooth"), _ => Loc.T("平衡", "Balanced") };
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = name, IsChecked = S.MemoryMode == mode, GroupName = "MemoryMode" };
            AutomationProperties.SetName(choice, name); choice.Checked += (_, _) => ChangeDev(s => s.MemoryMode = mode); modes.Children.Add(choice);
        }
        return modes;
    }
    private Grid SliderRow(string title, double value, double min, double max, double tick, string unit, Action<double> changed, string? help = null, string? automationId = null)
        => SliderRow(title, value, min, max, tick, unit, changed, help, null, automationId);

    // A slider row through the given values only (NumericControls).
    private Grid StepsRow(string title, double value, double[] steps, string unit, Action<double> changed, string? help = null)
        => SliderRow(title, value, steps[0], steps[^1], 1, unit, changed, help, steps, null);

    private Grid SliderRow(string title, double value, double min, double max, double tick, string unit, Action<double> changed, string? help, double[]? steps, string? automationId)
    {
        var row=new Grid { Height=44 };
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(174)});row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        row.Children.Add(SettingLabel(title, help is null ? null : () => help));
        var controls=NumericControls(title,value,min,max,tick,unit,changed,steps);controls.Slider.Margin=new Thickness(0,0,18,0);Grid.SetColumn(controls.Slider,1);row.Children.Add(controls.Slider);Grid.SetColumn(controls.Number,2);controls.Number.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(controls.Number);
        if (automationId is not null) AutomationProperties.SetAutomationId(controls.Slider, automationId);
        return row;
    }

    private FrameworkElement MouseWheelRow()
    {
        var title = Loc.T("鼠标滚轮", "Mouse wheel");
        var options = new UniformGrid { Columns = 3, Width = 324 };
        AutomationProperties.SetAutomationId(options, nameof(S.MouseWheel));
        foreach (var (action, label) in new[] { (MouseWheelAction.None, Loc.T("不做任何事", "Nothing")),
            (MouseWheelAction.Pages, Loc.T("切换页面", "Switch pages")), (MouseWheelAction.Volume, Loc.T("调整音量", "Volume")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "MouseWheel", IsChecked = S.MouseWheel == action };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => ChangeDev(s => s.MouseWheel = action); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.T("仅在展开的面板区域内滚动时生效；歌词、明细等会滚动的区域不受影响。",
            "Works only when the wheel is rolled over the expanded panel; areas that scroll, such as the lyrics and the details, are not affected."));
    }

    // Hover or click opens the collapsed panel (DeckSettings.ClickToExpand); chosen tells the expand delay's row whether it applies.
    private FrameworkElement ExpandWayRow(Action<bool> chosen)
    {
        var title = Loc.T("展开方式", "Expand on");
        var options = new UniformGrid { Columns = 2, Width = 216 };
        AutomationProperties.SetAutomationId(options, nameof(S.ClickToExpand));
        foreach (var (click, label) in new[] { (false, Loc.T("悬停展开", "Hover")), (true, Loc.T("点击展开", "Click")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "ExpandWay", IsChecked = S.ClickToExpand == click };
            AutomationProperties.SetName(option, title + " · " + label);
            option.Checked += (_, _) => { ChangeDev(s => s.ClickToExpand = click); chosen(click); };
            options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options));
    }

    private FrameworkElement ExpandPlaceRow()
    {
        var title = Loc.T("展开位置", "Expand at");
        var options = new UniformGrid { Columns = 2, Width = 216 };
        AutomationProperties.SetAutomationId(options, nameof(S.ExpandAtPointer));
        foreach (var (atPointer, label) in new[] { (false, Loc.T("正中间", "Middle")), (true, Loc.T("跟随鼠标", "Pointer")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "ExpandPlace", IsChecked = S.ExpandAtPointer == atPointer };
            AutomationProperties.SetName(option, title + " · " + label); option.Checked += (_, _) => ChangeDev(s => s.ExpandAtPointer = atPointer); options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options), help: () => Loc.T("刘海或胶囊比展开面板更宽时，悬停展开的面板所在的位置。",
            "Where the panel opens when hovered, if the notch or capsule is wider than the expanded panel."));
    }

    private FrameworkElement BehaviorRow(string id, string title, WindowBehavior selected, Action<WindowBehavior> changed, string? help = null)
    {
        // Pass-through keeps the style too, so it stands next to that choice. At the window's least width the longest Chinese title
        // ("有窗口与 BrimDeck 重叠时" with its mark) still fits beside the four; "Pass-through" needs a little more to stay on one line.
        var options = new UniformGrid { Columns = 4, Width = Loc.IsEnglish ? 408 : 376 };
        AutomationProperties.SetAutomationId(options, id);
        foreach (var behavior in new[] { WindowBehavior.Normal, WindowBehavior.PassThrough, WindowBehavior.Line, WindowBehavior.Hide })
        {
            var option = new RadioButton { Content = BehaviorName(behavior), Style = (Style)FindResource("SettingsSegment"), GroupName = "Behavior" + title, IsChecked = selected == behavior };
            AutomationProperties.SetName(option, title + " · " + BehaviorName(behavior)); option.Checked += (_, _) => changed(behavior); options.Children.Add(option);
        }
        return help is null ? Row(title, SegmentBorder(options)) : Row(title, SegmentBorder(options), help: () => help);
    }
    private (Slider Slider, Border Number) NumericControls(string title, double value, double min, double max, double tick, string unit, Action<double> changed, double[]? steps = null)
    {
        // The slider's position of a number, and the number of a position.
        double Position(double number) => steps is null ? Math.Clamp(Math.Round(number),min,max) : Array.IndexOf(steps,steps.MinBy(step=>Math.Abs(step-number)));
        double Number(double position) => steps is null ? position : steps[(int)Math.Round(position)];
        string Shown(double position) => Number(position).ToString(steps is null ? "0" : "0.#",CultureInfo.InvariantCulture);
        if(steps is not null){min=0;max=steps.Length-1;tick=1;}
        var slider = new Slider { Style=(Style)FindResource("SettingsSlider"),Minimum=min,Maximum=max,Value=Position(value),
            SmallChange=tick,LargeChange=tick*2,TickFrequency=tick,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center };
        var input = new TextBox { Style=(Style)FindResource("SettingsNumber"),Width=40,Text=Shown(slider.Value),VerticalAlignment=VerticalAlignment.Center };
        AutomationProperties.SetName(slider,title); AutomationProperties.SetName(input,Loc.T(title+"数值", title+" value"));
        var units=TextLine(unit,10,TextTertiary);units.Margin=new Thickness(4,0,6,0);units.VerticalAlignment=VerticalAlignment.Center;
        var minus=new RepeatButton { Style=(Style)FindResource("SettingsStepper"),Content="−" };
        var plus=new RepeatButton { Style=(Style)FindResource("SettingsStepper"),Content="+" };
        AutomationProperties.SetName(minus,Loc.T("减少"+title, "Decrease "+title));AutomationProperties.SetName(plus,Loc.T("增加"+title, "Increase "+title));
        // The framed box: the number, its unit, a divider and the steppers (NumberBox).
        var chip=NumberBox.Create(input,units,minus,plus,UI.Brush(Divider),UI.Brush(_palette.Input),UI.Brush(_palette.InputBorder));
        FieldFocus(chip, input, () => UI.Brush(_palette.InputBorder));
        void Move(double position)
        {
            var next=Math.Clamp(Math.Round(position),min,max);
            if(Math.Abs(slider.Value-next)<.01) { input.Text=Shown(next);return; }
            slider.Value=next;
        }
        slider.ValueChanged+=(_,_)=>{input.Text=Shown(slider.Value);changed(Number(slider.Value));};
        void Commit()
        {
            if(double.TryParse(input.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number))Move(Position(number));
            input.Text=Shown(slider.Value);
        }
        minus.Click+=(_,_)=>Move(slider.Value-tick);plus.Click+=(_,_)=>Move(slider.Value+tick);
        input.LostKeyboardFocus+=(_,_)=>Commit();
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Commit();e.Handled=true;}if(e.Key==Key.Escape){input.Text=Shown(slider.Value);e.Handled=true;}};
        return(slider,chip);
    }

}
