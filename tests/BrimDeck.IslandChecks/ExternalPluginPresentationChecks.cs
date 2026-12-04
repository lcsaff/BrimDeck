using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Shapes;
using BrimDeck;
using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;

// Offscreen WPF evidence for H3. This deliberately does not claim H4 desktop/input acceptance.
internal static partial class ExternalPluginPresentationChecks
{
    internal static int RunModel(string output)
    {
        try
        {
            if (Application.Current is null)
            {
                var app = new App(System.IO.Path.Combine(output, "isolated-profile"), output, Guid.NewGuid().ToString("N")) { ShutdownMode = ShutdownMode.OnExplicitShutdown, Offline = true };
                app.InitializeComponent();
            }
            Directory.CreateDirectory(output);
            Check(ExternalPluginWebView.CssColor("#80123456")=="#12345680"&&ExternalPluginWebView.CssColor("#123456")=="#123456","Web context converts WPF alpha colors to CSS channel order");
            var formatHotkey = typeof(ExternalPluginPage).GetMethod("FormatHotkey", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new Exception("FAIL shortcut recording needs safe key validation");
            Check(formatHotkey.Invoke(null, [Key.A, ModifierKeys.None]) is null && formatHotkey.Invoke(null, [Key.A, ModifierKeys.Shift]) is null,
                "unmodified and shift-only letters do not throw or register invalid shortcuts");
            Check(formatHotkey.Invoke(null, [Key.A, ModifierKeys.Control])?.ToString() == "Ctrl+A", "modified shortcut is recorded");
            foreach (string id in new[] { "example.editor", "sample.studio" })
            {
                var manifest = Manifest(id);
                manifest.Validate();
                var session = new ExternalPluginSession(manifest, AppContext.BaseDirectory);
                foreach (bool dark in new[] { false, true })
                foreach (double width in new[] { 700d, 530d, 360d, 840d })
                foreach (double dpi in new[] { 1d, 1.5d, 2d })
                {
                    var page = new ExternalPluginPage(session, id + ".page");
                    Theme(page, dark);
                    VisualTreeHelper.SetRootDpi(page, new DpiScale(dpi, dpi));
                    Layout(page, width, 250);
                    var source = Find<TextBox>(page, "source"); var target = Find<TextBox>(page, "target");
                    var language = Find<ComboBox>(page, "from");
                    Check(Walk(language).OfType<ToggleButton>().Single().Foreground.ToString() == language.Foreground.ToString(), "language selection template inherits current theme text color");
                    Check(Math.Abs(source.ActualWidth - target.ActualWidth) < 1 && target.IsReadOnly, "equal independently scrollable editors at " + width);
                    var badge = Find<Ellipse>(page, "connection");
                    var mark = Find<FrameworkElement>(page, "mark");
                    Check(badge.Width == 5 && badge.Height == 5 && badge.TranslatePoint(new Point(), mark).X > 12 && badge.TranslatePoint(new Point(), mark).Y < 3, "five DIP corner badge");
                    var buttons = Walk(page).OfType<Button>().Where(b => new[] { "copy", "capture", "settings" }.Contains(AutomationProperties.GetAutomationId(b))).ToArray();
                    Check(buttons.Select(AutomationProperties.GetAutomationId).SequenceEqual(new[] { "copy", "capture", "settings" }), "manifest button order");
                    if (id == "example.editor") Save(page, width, 250, dpi, System.IO.Path.Combine(output, $"offscreen-base-{(dark ? "dark" : "light")}-{width}-{dpi}.png"));
                    source.Text = string.Join("\n", Enumerable.Repeat("Long text with a finite editor viewport.", 80)); Layout(page, width, 250);
                    Check(source.ActualHeight < 250 && source.ExtentHeight > source.ViewportHeight, "editor placeholder wrapper preserves a finite scrolling viewport");
                    source.Text = "retained input and selection"; source.Select(3, 5);
                    Snapshot(page, new JsonObject { ["target"] = "Service unavailable", ["$tones"] = new JsonObject { ["target"] = "muted", ["connection"] = "negative" }, ["$visible"] = new JsonObject { ["capture"] = false } });
                    var icon = buttons[0].Content;
                    typeof(ExternalPluginPage).GetMethod("SetValue", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(FrameworkElement), typeof(string), typeof(bool)])!.Invoke(page, [buttons[0], "Copied", false]);
                    Check(ReferenceEquals(icon, buttons[0].Content) && AutomationProperties.GetName(buttons[0]) == "Copied", "value updates preserve fixed button icon and update accessible name");
                    Check(buttons[1].Visibility == Visibility.Collapsed, "snapshot applies visibility");
                    var muted = target.Foreground;
                    Theme(page, !dark);
                    Check(ReferenceEquals(source, Find<TextBox>(page, "source")) && source.SelectionStart == 3 && source.SelectionLength == 5 && source.Text.StartsWith("retained"), "theme update retains editors and selection");
                    Check(!Equals(muted.ToString(), target.Foreground.ToString()), "muted tone follows theme");
                    Theme(page, dark);
                    Layout(page, width, 250);
                    if (id == "example.editor") Save(page, width, 250, dpi, System.IO.Path.Combine(output, $"offscreen-{(dark ? "dark" : "light")}-{width}-{dpi}.png"));
                }
                foreach (bool formDark in new[] { false, true })
                {
                var form = new ExternalPluginPage(session, id + ".settings");
                Theme(form, formDark, settings: true); Layout(form, 700, 560);
                var secret = Walk(form).OfType<PasswordBox>().Single();
                Check(AutomationProperties.GetName(secret) == "API Key", "password has accessible name");
                var revealed = Walk(form).OfType<TextBox>().Single(box => box.Visibility == Visibility.Collapsed && AutomationProperties.GetName(box) == "API Key");
                Check(secret.Foreground.ToString() == UI.Brush(new SettingsPalette(formDark).Primary).ToString() && revealed.Foreground.ToString() == secret.Foreground.ToString(), "masked and revealed password use actual settings palette under application styles");
                var endAction = Find<Button>(form, "end-action");
                Check(Walk(endAction).OfType<TextBlock>().Any(text => text.Text == "Check"), "default icon action retains visible label");
                Check(endAction.TranslatePoint(new Point(endAction.ActualWidth, 0), form).X > 690, "ordinary row aligns end action to available right edge");
                var hidden = Find<TextBox>(form, "discovered");
                Snapshot(form, new JsonObject { ["$visible"] = new JsonObject { ["discovered"] = false } });
                Check(hidden.Visibility == Visibility.Collapsed, "field visibility collapses its wrapper");
                Save(form, 700, 560, 1, System.IO.Path.Combine(output, id + $"-settings-{(formDark ? "dark" : "light")}-offscreen.png"));
                }
            }
            Console.WriteLine("PASS H3 offscreen WPF model checks; H4 desktop acceptance remains pending.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static PluginManifest Manifest(string id) => new()
    {
        Id = id, Version = "1.0.0", Name = "Generic editor", Author = "Checks", Entry = "unused.exe", Protocol = new(1, 1), RequiredFeatures = ["declarative-ui-v2"],
        Contributions = [new() { Id = id + ".page", Kind = "page", Title = "Editor", Layout = "split-editor", Controls = [
            new() { Id = "toolbar", Kind = "row", Variant = "toolbar", Children = [
                new() { Id = "languages", Kind = "row", Children = [
                    new() { Id = "mark", Kind = "group", Variant = "icon-badge", Icon = "languages", Children = [new() { Id = "connection", Kind = "status", Variant = "dot", Label = "Connection" }] },
                    new() { Id = "from", Kind = "select", Value = "Automatic", Items = ["Automatic", "English"], Label = "From", LabelMode = "accessible" },
                    new() { Id = "swap", Kind = "button", Variant = "icon", Icon = "arrow-right-left", Label = "Swap" },
                    new() { Id = "to", Kind = "select", Value = "Chinese", Items = ["Chinese", "English"], Label = "To", LabelMode = "accessible" }] },
                new() { Id = "trailing", Kind = "row", Variant = "trailing", Alignment = "end", Children = [
                    new() { Id = "copy", Kind = "button", Variant = "icon", Icon = "copy", Label = "Copy" },
                    new() { Id = "capture", Kind = "button", Variant = "icon", Icon = "scan-text", Label = "Capture" },
                    new() { Id = "settings", Kind = "button", Variant = "icon", Icon = "settings-2", Label = "Settings" }] }] },
            new() { Id = "editors", Kind = "columns", Children = [
                new() { Id = "source", Kind = "input", Variant = "editor", Label = "Source", LabelMode = "accessible", Placeholder = "Enter text", Multiline = true, Value = "Good design makes everyday tasks feel effortless.\n\nA clear hierarchy helps you focus on what matters." },
                new() { Id = "target", Kind = "output", Variant = "editor", Label = "Result", LabelMode = "accessible", Multiline = true, Value = "好的设计，让日常操作变得轻松自然。\n\n清晰的层级，帮助你专注于真正重要的内容。" }] }] },
            new() { Id = id + ".settings", Kind = "settings", Title = "Settings", Layout = "settings-form", Controls = [
                new() { Id = "service", Kind = "group", Variant = "section", Label = "Service", Children = [
                    new() { Id = "endpoint", Kind = "input", Label = "Service address", Value = "http://127.0.0.1:8088", Description = "A local or network service address." },
                    new() { Id = "key", Kind = "input", Label = "API Key", Secret = true, Placeholder = "Optional", Description = "Stored locally." },
                    new() { Id = "discovered", Kind = "output", Label = "Discovered service", Value = "http://192.0.2.1" }] },
                new() { Id = "shortcuts", Kind = "group", Variant = "section", Label = "Shortcuts", Children = [
                    new() { Id = "open-key", Kind = "input", Variant = "hotkey", Label = "Open", Value = "Ctrl+Alt+T", Description = "Open or close the panel." }] },
                new() { Id = "action-row", Kind = "row", Variant = "field-row", Children = [new() { Id = "action-state", Kind = "status", Value = "Ready" }, new() { Id = "end-action", Kind = "button", Icon = "radar", Label = "Check", Alignment = "end" }] }] }]
    };
    private static void Theme(ExternalPluginPage page, bool dark, bool settings = false)
    {
        var look = new PanelLook(null);
        look.Use(new BrimDeck.Core.DeckSettings { PanelTheme = dark ? BrimDeck.Core.PanelThemes.Dark : BrimDeck.Core.PanelThemes.Light });
        typeof(ExternalPluginPage).GetMethod("UpdatePresentation", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(page, [look, settings ? new SettingsPalette(dark) : null]);
    }
    private static void Snapshot(ExternalPluginPage page, JsonObject snapshot) => typeof(ExternalPluginPage).GetMethod("ApplySnapshot", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, [snapshot]);
    private static void Layout(FrameworkElement element, double width, double height) { element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height)); element.UpdateLayout(); }
    private static T Find<T>(DependencyObject root, string id) where T : FrameworkElement => Walk(root).OfType<T>().Single(e => AutomationProperties.GetAutomationId(e) == id);
    private static IEnumerable<DependencyObject> Walk(DependencyObject root) { yield return root; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Walk(VisualTreeHelper.GetChild(root, i))) yield return child; }
    private static void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL " + name); Console.WriteLine("PASS " + name); }
    private static void Save(FrameworkElement element, double width, double height, double dpi, string path)
    {
        var bitmap = new RenderTargetBitmap((int)(width * dpi), (int)(height * dpi), dpi * 96, dpi * 96, PixelFormats.Pbgra32);
        var backdrop = new DrawingVisual(); using (var drawing = backdrop.RenderOpen()) drawing.DrawRectangle((Brush)element.FindResource("ExternalSurface"), null, new Rect(0, 0, width, height));
        bitmap.Render(backdrop); bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
    }
}
