using System.IO;
using System.Globalization;
using System.Diagnostics;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Themes;

internal sealed partial class ThemeSettingsView(IDesktopPlatform desktop, DesktopViewRequest request, CancellationToken lifetime)
{
    private readonly StackPanel _view = new();
    private readonly StackPanel _cards = new();
    private readonly StackPanel _details = new();
    private readonly StackPanel _editor = new();
    private readonly StackPanel _daylight = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private string Folder => Path.Combine(desktop.DataDirectory, "themes");

    internal FrameworkElement Build()
    {
        _view.Children.Add(_cards);
        _view.Children.Add(_details);
        _view.Children.Add(_editor);
        _view.Children.Add(_status);
        ShowCards();
        return _view;
    }

    private PanelThemeInfo Current() => PanelThemes.Find(desktop.Profile(request.ProfileId).PanelTheme,
        request.Palette.IsDark, PanelThemes.LoadFolder(Folder));

    private void Reload()
    {
        desktop.ReloadPanelAppearance();
        ShowCards();
    }

    private void ShowCards()
    {
        _cards.Children.Clear();
        var users = PanelThemes.InAddedOrder(PanelThemes.LoadFolder(Folder)).ToArray();
        var chosen = PanelThemes.NormalizeId(desktop.Profile(request.ProfileId).PanelTheme);
        Section(_cards, Loc.T("基础", "Basics"));
        var basic = CardGrid();
        basic.Children.Add(ThemeCard(PanelThemes.SystemId, Loc.T("跟随系统", "System"), PanelThemes.Find(PanelThemes.SystemId, request.Palette.IsDark, users), chosen));
        foreach (var theme in PanelThemes.BuiltIns.Where(theme => theme.Kind == PanelThemeKind.Basic))
            basic.Children.Add(ThemeCard(theme.Id, theme.DisplayName, theme, chosen));
        _cards.Children.Add(basic);
        Section(_cards, Loc.T("更多主题", "More themes"));
        var extensions = CardGrid();
        foreach (var theme in PanelThemes.BuiltIns.Where(theme => theme.Kind == PanelThemeKind.Extension).OrderBy(theme => ThemeOrder(theme.Id)))
            extensions.Children.Add(ThemeCard(theme.Id, theme.DisplayName, theme, chosen));
        _cards.Children.Add(extensions);
        CustomCards(users, chosen);
        ShowDetails();
        Edit(Current());
    }

    private void Apply(PanelThemeInfo theme)
    {
        var profile = desktop.Profile(request.ProfileId).Copy();
        var current = Current();
        PanelThemes.SwitchTheme(profile, profile.PanelTheme, PanelThemes.Resolve(current), theme.Id, PanelThemes.Resolve(theme));
        desktop.ApplyProfile(request.ProfileId, profile);
        ShowDetails();
        Edit(theme);
        _status.Text = Loc.T($"已使用 {theme.DisplayName}", $"Using {theme.DisplayName}");
    }

    private void Edit(PanelThemeInfo theme, DaylightLook look = DaylightLook.Day)
    {
        _editor.Children.Clear();
        string? path = theme.Path;
        var originalPalette = PanelThemes.Build(theme.Id, DraftBaseFile(), look);
        var fileLayer = look switch { DaylightLook.Night => theme.File.Night ?? new(), DaylightLook.Dusk => theme.File.Dusk ?? new(), _ => theme.File };
        var layer = look switch { DaylightLook.Night => "night", DaylightLook.Dusk => "dusk", _ => null };
        var palette = _drafts.TryGetValue((theme.Id, look), out var keptDraft) ? DraftPalette(keptDraft) : originalPalette;
        var name = new TextBox { Text = _draftNames.GetValueOrDefault(theme.Id) ?? theme.DisplayName, MaxLength = 96 };
        var sample = new ContentControl { Content = Sample(palette) };
        var fields = new List<(string Key, TextBox Input)>();
        var effects = new List<(string Key, TextBox Input)>();
        var apps = new List<(string Key, TextBox Input)>();
        var colorRows = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal);
        var appRows = new List<FrameworkElement>();
        var effectRows = new List<FrameworkElement>();
        _undoAll = Button(Loc.T("撤销全部修改", "Undo all changes"), "theme.cancel", () => { DiscardDrafts(theme.Id); Edit(theme, look); });
        Style(_undoAll, "SettingsLink");
        _undoAll.Visibility = _drafts.Any(item => item.Key.Id == theme.Id && !item.Value.IsEmpty) ? Visibility.Visible : Visibility.Collapsed;
        Section(_editor, Loc.T("颜色", "Colors"), _undoAll);
        // The preview is local to the editor: unsaved colors never replace the cards or active panel.
        sample.Margin = new Thickness(0, 0, 0, 12);
        var preview = new Expander { Header = Loc.T("预览修改", "Preview changes"), Content = sample, IsExpanded = false, Margin = new Thickness(0, 0, 0, 12) };

        var looks = new ComboBox { ItemsSource = new[] { Loc.T("日间", "Day"), Loc.T("黄昏", "Dusk"), Loc.T("夜间", "Night") }, SelectedIndex = (int)look };
        AutomationProperties.SetAutomationId(looks, "theme.look");
        looks.SelectionChanged += (_, _) =>
        {
            if (looks.SelectedIndex < 0 || (DaylightLook)looks.SelectedIndex == look) return;
            if (Draft(requireValid: true) is not { } pending) { looks.SelectedIndex = (int)look; return; }
            _drafts[(theme.Id, look)] = pending; _draftNames[theme.Id] = name.Text;
            Edit(theme, (DaylightLook)looks.SelectedIndex);
        };
        Style(looks, "SettingsCombo"); looks.MinWidth = 150;

        bool deriving = false;
        var editingPalette = palette;
        foreach (var token in PanelThemes.Tokens)
        {
            var input = new TextBox { Text = palette.WrittenColors[token.Key].ToString(), MaxLength = 9, Width = 120 };
            AutomationProperties.SetAutomationId(input, "theme.color." + token.Key);
            fields.Add((token.Key, input));
            string caption = token.Key == PanelThemes.BackgroundKey ? Loc.T("背景", "Background") : token.Key == PanelThemes.ForegroundKey ? Loc.T("前景", "Foreground") : token.Key == PanelThemes.AccentKey ? Loc.T("强调色", "Accent") : Loc.T(token.Chinese, token.English);
            string note = token.Key == PanelThemes.BackgroundKey ? Loc.T("刘海、胶囊与展开面板的底色", "The surface of the notch, capsule and panel") : token.Key == PanelThemes.ForegroundKey ? Loc.T("主要文字；次要文字、分隔线与控件底色由它生成", "Primary text; secondary text, dividers and fills follow from it") : token.Key == PanelThemes.AccentKey ? Loc.T("键盘焦点与选中的日期", "Keyboard focus and chosen dates") : "colors." + token.Key;
            colorRows[token.Key] = ColorRow(caption, note, input);
            input.TextChanged += (_, _) =>
            {
                if (!deriving && PanelThemes.SeedKeys.Contains(token.Key) && ThemeColor.TryParse(input.Text, out var seed))
                {
                    deriving = true;
                    try
                    {
                        foreach (var (key, color) in PanelThemes.Derive(editingPalette, token.Key, seed))
                            if (key != token.Key && fields.FirstOrDefault(field => field.Key == key).Input is { } related)
                                related.Text = color.ToString();
                    }
                    finally { deriving = false; }
                }
                if (Draft(requireValid: false) is { } draft)
                {
                    editingPalette = DraftPalette(draft);
                    sample.Content = Sample(editingPalette);
                    _drafts[(theme.Id, look)] = draft; UpdateSaveTile(theme.Id);
                }
            };
        }

        foreach (var key in PanelThemes.AppKeys)
        {
            var input = new TextBox { Text = palette.WrittenApps[key].ToString(), MaxLength = 9, Width = 120 };
            AutomationProperties.SetAutomationId(input, "theme.app." + key);
            apps.Add((key, input));
            appRows.Add(ColorRow(AppName(key), "apps." + key, input));
            input.TextChanged += (_, _) => { if (Draft(requireValid: false) is { } draft) { sample.Content = Preview(draft); _drafts[(theme.Id, look)] = draft; UpdateSaveTile(theme.Id); } };
        }
        foreach (var key in PanelThemes.EffectKeys)
        {
            var input = new TextBox { Text = PanelThemes.Effect(palette.Effects, key).ToString("0.###", CultureInfo.CurrentCulture), Width = 120 };
            AutomationProperties.SetAutomationId(input, "theme.effect." + key);
            effects.Add((key, input));
            effectRows.Add(EffectRow(key, input, originalPalette));
            input.TextChanged += (_, _) =>
            {
                if (Draft(requireValid: true) is { } draft)
                { sample.Content = Preview(draft); _drafts[(theme.Id, look)] = draft; UpdateSaveTile(theme.Id); }
            };
        }
        var seeds = new[] { PanelThemes.BackgroundKey, PanelThemes.ForegroundKey, PanelThemes.AccentKey };
        Group(_editor, seeds.Select(key => colorRows[key]));
        var advanced = new StackPanel { Visibility = _advancedOpen ? Visibility.Visible : Visibility.Collapsed };
        Button toggle = null!;
        toggle = Button(_advancedOpen ? Loc.T("收起高级设置 ▴", "Hide advanced ▴") : Loc.T("高级设置 ▾", "Advanced ▾"), "theme.advanced", () =>
        {
            _advancedOpen = !_advancedOpen;
            advanced.Visibility = _advancedOpen ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = _advancedOpen ? Loc.T("收起高级设置 ▴", "Hide advanced ▴") : Loc.T("高级设置 ▾", "Advanced ▾");
        });
        Style(toggle, "SettingsLink"); toggle.Margin = new Thickness(0, -12, 0, 20);
        _editor.Children.Add(toggle);
        if (theme.File.Night != null || theme.File.Dusk != null) advanced.Children.Add(Row(Loc.T("编辑外观", "Edit look"), looks));
        foreach (var (chinese, english, keys) in TokenGroups)
        {
            var rows = keys.Where(key => !seeds.Contains(key) && colorRows.ContainsKey(key)).Select(key => colorRows[key]).ToArray();
            if (rows.Length == 0) continue;
            Section(advanced, Loc.T(chinese, english)); Group(advanced, rows);
        }
        Section(advanced, Loc.T("应用默认颜色", "Default app colors")); Group(advanced, appRows);
        Section(advanced, Loc.T("效果", "Effects")); Group(advanced, effectRows);
        if (path != null) advanced.Children.Add(Row(Loc.T("主题名称", "Theme name"), name));
        advanced.Children.Add(preview);
        _editor.Children.Add(advanced);
        var actions = new WrapPanel();
        _editor.Children.Add(actions);
        var save = Button(Loc.T("保存主题", "Save theme"), "theme.commitDraft", () =>
        {
            var draft = Draft(requireValid: true) ?? throw new InvalidDataException(Loc.T("颜色必须是 #RRGGBB 或 #AARRGGBB。", "Use #RRGGBB or #AARRGGBB for colors."));
            _drafts[(theme.Id, look)] = draft;
            path ??= PanelThemes.CreateFromTemplate(Folder, PanelThemes.Resolve(theme), theme.BuiltIn ? theme.Id : null, theme.File);
            var text = File.ReadAllText(path);
            foreach (var savedLook in new[] { DaylightLook.Day, DaylightLook.Dusk, DaylightLook.Night })
                if (_drafts.TryGetValue((theme.Id, savedLook), out var savedDraft))
                    text = PanelThemes.WriteDraft(text, savedDraft, savedLook switch { DaylightLook.Dusk => "dusk", DaylightLook.Night => "night", _ => null });
            if (look == DaylightLook.Dusk && PanelThemes.Parse(text).Night is null)
                text = PanelThemes.WriteDraft(text, new PanelThemeDraft(theme.Id) { Colors = { ["surface"] = palette.Surface.ToString() } }, "night");
            var title = name.Text.Trim();
            if (title.Length > 0 && title != theme.DisplayName) text = PanelThemes.Renamed(text, title);
            Write(path, text);
            DiscardDrafts(theme.Id);
            _editor.Children.Clear();
            Reload();
            if (PanelThemes.LoadFolder(Folder).FirstOrDefault(item => item.Path == path) is { } saved) Apply(saved);
        });
        if (path != null) actions.Children.Add(Button(Loc.T("删除主题", "Delete theme"), "theme.delete", () =>
        {
            if (MessageBox.Show(Window.GetWindow(_view), Loc.T($"删除“{theme.DisplayName}”？", $"Delete {theme.DisplayName}?"),
                Loc.T("面板主题", "Panel themes"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (lifetime.IsCancellationRequested) return;
            File.Delete(path);
            _editor.Children.Clear();
            Reload();
        }));
        _saveEditedTheme = () => save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        UpdateSaveTile(theme.Id);
        return;

        FrameworkElement Preview(PanelThemeDraft draft) => Sample(DraftPalette(draft));

        PanelThemeFile DraftBaseFile()
        {
            var file = PanelThemes.ApplyDraft(theme.File, null);
            if (look != DaylightLook.Day && _drafts.TryGetValue((theme.Id, DaylightLook.Day), out var dayDraft))
                file = PanelThemes.ApplyDraft(file, dayDraft);
            return file;
        }
        PanelPalette DraftPalette(PanelThemeDraft draft)
        {
            var file = DraftBaseFile();
            var edited = PanelThemes.ApplyDraft(fileLayer, draft);
            if (look == DaylightLook.Night) file.Night = edited;
            else if (look == DaylightLook.Dusk) file.Dusk = edited;
            else file = edited;
            return PanelThemes.Build(theme.Id, file, look);
        }

        PanelThemeDraft? Draft(bool requireValid)
        {
            var draft = new PanelThemeDraft(theme.Id);
            foreach (var (key, input) in fields)
            {
                if (!ThemeColor.TryParse(input.Text, out var color))
                {
                    if (requireValid) return null;
                    continue;
                }
                if (originalPalette.WrittenColors[key] != color) draft.SetColor(fileLayer, key, color);
            }
            foreach (var (key, input) in apps)
            {
                if (!ThemeColor.TryParse(input.Text, out var color)) { if (requireValid) return null; continue; }
                if (originalPalette.WrittenApps[key] != color) draft.SetApp(fileLayer, key, color);
            }
            foreach (var (key, input) in effects)
            {
                var (minimum, maximum, _) = PanelThemes.EffectRange(key);
                if (!double.TryParse(input.Text, out var value) || !double.IsFinite(value) || value < minimum || value > maximum)
                {
                    if (requireValid) return null;
                    continue;
                }
                if (value != PanelThemes.Effect(originalPalette.Effects, key)) draft.SetEffect(fileLayer, key, value);
            }
            return draft;
        }
    }

    private void ShowDaylight()
    {
        _daylight.Children.Clear();
        var file = Current().File;
        if (file.Night is null) return;
        var profile = desktop.Profile(request.ProfileId);
        var (day, night) = PanelThemes.DaylightHours(file, profile.ThemeDaylight);
        bool system = PanelThemes.DaylightModeOf(file, profile.ThemeDaylight) == DaylightMode.System;
        bool ownSystem = PanelThemes.DaylightModeOf(file) == DaylightMode.System;
        var times = Enumerable.Range(0, 48).Select(index => TimeSpan.FromMinutes(30 * index)).Append(day).Append(night).Distinct().Order()
            .Select(PanelThemes.FormatTimeOfDay).ToArray();
        var from = new ComboBox { ItemsSource = times, SelectedItem = PanelThemes.FormatTimeOfDay(day), IsEnabled = !system };
        var to = new ComboBox { ItemsSource = times, SelectedItem = PanelThemes.FormatTimeOfDay(night), IsEnabled = !system };
        var follow = new CheckBox { IsChecked = system };
        Style(follow, "SettingsToggle");
        AutomationProperties.SetAutomationId(from, "theme.day");
        AutomationProperties.SetAutomationId(to, "theme.night");
        AutomationProperties.SetAutomationId(follow, "theme.followWindows");
        _daylight.Children.Add(Row(Loc.T("跟随系统深浅", "Follow Windows"), follow));
        from.Width = to.Width = 84; Style(from, "SettingsCombo"); Style(to, "SettingsCombo");
        var hours = new StackPanel { Orientation = Orientation.Horizontal };
        hours.Children.Add(from); hours.Children.Add(new TextBlock { Text = "–", Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }); hours.Children.Add(to);
        _daylight.Children.Add(Row(Loc.T("白天时段", "Daytime"), hours));
        string shownFrom = (string)from.SelectedItem, shownTo = (string)to.SelectedItem;
        bool reverting = false;
        void Save(bool followWindows)
        {
            if (lifetime.IsCancellationRequested) return;
            var next = desktop.Profile(request.ProfileId).Copy();
            var hours = shownFrom + "-" + shownTo;
            next.ThemeDaylight = followWindows ? (ownSystem ? "" : PanelThemes.SystemDaylight)
                : !ownSystem && hours == PanelThemes.FormatDaylight(day, night) && (day, night) == PanelThemes.DaylightHours(file) ? "" : hours;
            desktop.ApplyProfile(request.ProfileId, next);
        }
        follow.Click += (_, _) =>
        {
            bool value = follow.IsChecked == true;
            from.IsEnabled = to.IsEnabled = !value;
            Save(value);
        };
        void Changed(ComboBox changed)
        {
            if (reverting) return;
            if (Equals(from.SelectedItem, to.SelectedItem))
            {
                reverting = true;
                changed.SelectedItem = ReferenceEquals(changed, from) ? shownFrom : shownTo;
                reverting = false;
                return;
            }
            shownFrom = (string)from.SelectedItem; shownTo = (string)to.SelectedItem;
            Save(false);
        }
        from.SelectionChanged += (_, _) => Changed(from);
        to.SelectionChanged += (_, _) => Changed(to);
    }

    private static string EffectName(string key) => key switch
    {
        "rimWidth" => Loc.T("描边宽度", "Rim width"), "shadowBlur" => Loc.T("阴影模糊", "Shadow blur"),
        "shadowDepth" => Loc.T("阴影距离", "Shadow depth"), "shadowOpacity" => Loc.T("阴影不透明度", "Shadow opacity"),
        "scanlines" => Loc.T("扫描线不透明度", "Scanline opacity"), "pixel" => Loc.T("像素大小", "Pixel size"),
        "texture" => Loc.T("纹理不透明度", "Texture opacity"), _ => key
    };

    private FrameworkElement Row(string title, FrameworkElement value) => request.Controls?.Row(title, value)
        ?? new StackPanel { Children = { new TextBlock { Text = title }, value } };

    private Button Button(string title, string id, Action action)
    {
        var button = new Button { Content = title, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 4, 3) };
        Style(button, "SettingsButton");
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) =>
        {
            if (lifetime.IsCancellationRequested) return;
            _status.Text = "";
            try { action(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or Win32Exception or InvalidDataException)
            { _status.Text = error.Message; }
        };
        return button;
    }

    private static void Write(string path, string text)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
