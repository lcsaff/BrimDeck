using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

internal static class ThemeParityChecks
{
    internal static int Run(string builtHost)
    {
        var temp = Directory.CreateTempSubdirectory("BrimDeck-theme-parity-");
        string data = Path.Combine(temp.FullName, "data"), install = Path.Combine(temp.FullName, "install");
        foreach (var source in Directory.EnumerateFiles(Path.Combine(builtHost, "plugins"), "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(install, "plugins", Path.GetRelativePath(Path.Combine(builtHost, "plugins"), source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
        }
        Directory.CreateDirectory(Path.Combine(data, "themes"));
        string path = Path.Combine(data, "themes", "parity.json");
        File.WriteAllText(path, """{"formatVersion":1,"id":"parity","name":"Parity","base":"dark","night":{"colors":{"surface":"#121212"}},"daylight":{"day":"06:45","night":"19:30"},"effects":{"surfaceGradient":["#182838","#080818"]},"apps":{"codex":"#54B098"}}""");
        var store = new SettingsStore(data, "1.4.0-alpha.2");
        var settings = store.Load();
        foreach (string id in File.ReadAllLines(Path.Combine(Repository(), "plugins", "official.txt")).Where(line => line.StartsWith("brimdeck.")))
            settings.SetPluginEnabled(id.Trim(), id.Trim() == "brimdeck.themes");
        settings.PanelTheme = "parity";
        settings.Language = Loc.Chinese;
        store.Save(settings);
        var app = new App(data, install, Guid.NewGuid().ToString("N")) { Offline = true };
        app.InitializeComponent();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var stop = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                app.ShowPluginSettings("legacy:8");
                var window = app.Windows.OfType<SettingsWindow>().Single();
                window.UpdateLayout();
                var search = Find<TextBox>(window, "settings.search");
                search.Text = "colors";
                window.UpdateLayout();
                Check(All(window).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "settings.search.result.settings.theme"), "English theme search works in Chinese navigation");
                search.Text = "配色";
                window.UpdateLayout();
                Check(All(window).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "settings.search.result.settings.theme")
                    && !All(window).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "settings.search.result.brimdeck.themes.settings"),
                    "legacy theme terms reach the original mixed page without a duplicate package page");
                app.ShowPluginSettings("brimdeck.themes.settings");
                Check(All(window).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "settings.theme").Tag?.ToString() == "Selected",
                    "the package settings command resolves to its original core placement");
                app.ShowPluginSettings("legacy:8");
                window.UpdateLayout();
                var follow = Find<CheckBox>(window, "theme.followWindows");
                var day = Find<ComboBox>(window, "theme.day");
                var night = Find<ComboBox>(window, "theme.night");
                Check(day.SelectedItem?.ToString() == "06:45", "theme daylight preserves a non-half-hour file value");
                follow.IsChecked = true;
                follow.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Check(app.Settings.ThemeDaylight == PanelThemes.SystemDaylight && !day.IsEnabled, "follow Windows updates the current profile and disables hours");
                follow.IsChecked = false;
                follow.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                day.SelectedItem = "08:00";
                Check(app.Settings.ThemeDaylight == "08:00-19:30", "daylight hours update the real current profile");
                day.SelectedItem = "19:30";
                Check(day.SelectedItem?.ToString() == "08:00" && app.Settings.ThemeDaylight == "08:00-19:30", "equal daylight endpoints are rejected");
                Find<Button>(window, "theme.edit.parity").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Find<Button>(window, "theme.advanced").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var previewToggle = All(window).OfType<Expander>().Single(item => item.Content is ContentControl control
                    && control.Content is FrameworkElement element && AutomationProperties.GetAutomationId(element) == "theme.preview");
                previewToggle.IsExpanded = true;
                window.UpdateLayout();
                Check(All(window).OfType<FrameworkElement>().Count(element=>AutomationProperties.GetAutomationId(element)=="theme.preview")==1,"the editor keeps one unique preview automation target");
                Check(All(previewToggle).OfType<IslandBorder>().Any(border => border.Gradient is LinearGradientBrush), "theme preview renders its surface gradient on the original island scene");
                var appColor = Find<TextBox>(window, "theme.app.codex");
                appColor.Text = "#AABBCC";
                search.Text = "startup";
                window.UpdateLayout();
                Check(Find<TextBox>(window, "theme.app.codex") == appColor && appColor.Text == "#AABBCC",
                    "Global search preserves the open theme editor and its unsaved color draft");
                search.Clear();
                var foreground = Find<TextBox>(window, "theme.color.textPrimary");
                string previousForeground = foreground.Text;
                Find<TextBox>(window, "theme.color.surface").Text = "#F0F0F0";
                Check(foreground.Text != previousForeground, "changing the background seed derives readable foreground and related colors");
                Find<TextBox>(window, "theme.effect.shadowBlur").Text = "27";
                window.UpdateLayout();
                Check(All(Find<FrameworkElement>(window, "theme.preview")).OfType<Grid>().Any(grid => grid.Effect is DropShadowEffect { BlurRadius: 27 }),
                    "numeric effect edits update the original island shadow in the unsaved preview");
                Find<Button>(window, "theme.save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(PanelThemes.Parse(File.ReadAllText(path)).Apps?["codex"] == "#AABBCC", "app default colors persist through the independent theme editor");
                Check(All(window).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "theme.open.parity"), "advanced file-based graphics and motion remain reachable");
                var external = new PanelThemeDraft("parity");
                external.SetEffect(PanelThemes.Parse(File.ReadAllText(path)), "shadowBlur", 31);
                File.WriteAllText(path, PanelThemes.WriteDraft(File.ReadAllText(path), external));
                Find<Button>(window, "theme.reload").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(PanelTheme.Current.Effects.ShadowBlur == 31, "reloading an externally edited theme reaches the real panel palette");
                app.Shutdown();
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        }, DispatcherPriority.ApplicationIdle);
        int result = app.Run();
        try { temp.Delete(true); } catch (IOException) { }
        return result;
    }

    private static string Repository()
    {
        var directory = new DirectoryInfo(Environment.CurrentDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "plugins", "official.txt"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root");
    }
    private static void Check(bool value, string label) { if (!value) throw new InvalidOperationException(label); Console.WriteLine("PASS " + label); }
    private static T Find<T>(DependencyObject root, string id) where T : FrameworkElement => All(root).OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);
    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in All(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
}
