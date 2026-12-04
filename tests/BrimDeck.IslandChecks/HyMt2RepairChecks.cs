using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.PluginHost;

internal static class HyMt2RepairChecks
{
    internal static int Run(string brokenArchive, string repairedArchive)
    {
        var root = Directory.CreateTempSubdirectory("brimdeck-hy-repair-").FullName;
        var app = new App(Path.Combine(root, "data"), Path.Combine(root, "install"), Guid.NewGuid().ToString("N")) { Offline = true };
        app.InitializeComponent();
        bool failed = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                while (app.Plugins is null) await Task.Delay(20, timeout.Token);
                var broken = app.PreviewExternalPackage(brokenArchive);
                await app.ImportExternalPackageAsync(brokenArchive, broken.Digest);
                var before = await app.Plugins.ExecuteAsync("hymt2.translator.open");
                while (app.Plugins.Plugins.Any(plugin => plugin.Status == PluginStatus.Stopping)) await Task.Delay(20, timeout.Token);
                Check(!before.Success && app.Plugins.Plugins.Single(plugin => plugin.Id == "hymt2.translator").Error?.Contains("Plugin exited before connecting.") == true,
                    "the installed broken build reproduces the reported startup error: " + before.Error);
                var settings = app.Settings.Copy();
                PluginSettings.Write(settings, "hymt2.translator", null, new JsonObject { ["target"] = "日语", ["repair-marker"] = "preserve", ["hotkey.hymt2.translator.open-hotkey"] = "Ctrl+Alt+Y" });
                PluginSettings.Write(settings, "example.other", null, new JsonObject { ["marker"] = "other-package" });
                app.UpdateSettings(settings);
                var repaired = app.PreviewExternalPackage(repairedArchive);
                await app.ImportExternalPackageAsync(repairedArchive, repaired.Digest);
                Check(app.ExternalManifest("hymt2.translator")?.Version == "1.3.0", "normal 1.3.0 replaces the broken 1.2.0 package through the host updater");
                Check(app.PackageOperationError("hymt2.translator") is null, "replacement handshake and initialization succeed");
                var values = PluginSettings.Read(app.Settings, "hymt2.translator", null);
                Check(values["target"]?.GetValue<string>() == "日语" && values["repair-marker"]?.GetValue<string>() == "preserve"
                    && values["hotkey.hymt2.translator.open-hotkey"]?.GetValue<string>() == "Ctrl+Alt+Y", "repair preserves plugin preferences and custom hotkeys");
                Check(PluginSettings.Read(app.Settings, "example.other", null)["marker"]?.GetValue<string>() == "other-package", "repair preserves another package's settings");
                Check((await app.Plugins.ExecuteAsync("hymt2.translator.open")).Success, "the repaired plugin executes its real open command");
                app.ShowPluginSettings("hymt2.translator.settings");
                var window = app.Windows.OfType<SettingsWindow>().Single();
                while (!Walk(window).OfType<ExternalPluginPage>().Any(page => page.Ready)) await Task.Delay(20, timeout.Token);
                Check(Walk(window).OfType<TextBox>().Any(box => AutomationProperties.GetAutomationId(box) == "endpoint"), "connection settings render on the independent plugin settings page");
                var hotkey = Walk(window).OfType<TextBox>().Single(box => AutomationProperties.GetAutomationId(box) == "hotkeyOpen");
                Check(hotkey.Text == "Ctrl+Alt+Y", "plugin settings show the preserved shortcut");
                hotkey.Text = "Ctrl+Alt+U";
                while (PluginSettings.Read(app.Settings, "hymt2.translator", null)["hotkey.hymt2.translator.open-hotkey"]?.GetValue<string>() != "Ctrl+Alt+U") await Task.Delay(20, timeout.Token);
                Check(true, "editing the shortcut on the plugin settings page persists through the public SDK");
                window.OpenSettingsRoute("settings.plugins", null);
                var body = (FrameworkElement)typeof(SettingsWindow).GetField("_settingsBody", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                Check(!Walk(body).OfType<TextBox>().Any(box => AutomationProperties.GetAutomationId(box) != "settings.plugins.filter")
                    && !Walk(body).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button).StartsWith("hymt2.translator.")
                        && !AutomationProperties.GetAutomationId(button).EndsWith(".remove")), "Hy-MT2 management has no business actions or shortcut editors");
            }
            catch (Exception error) { Console.Error.WriteLine(error); failed = true; }
            finally { app.ExitApplication(); }
        });
        app.Run();
        return failed || timeout.IsCancellationRequested ? 1 : 0;
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }
    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Walk(child)) yield return descendant;
    }
}
