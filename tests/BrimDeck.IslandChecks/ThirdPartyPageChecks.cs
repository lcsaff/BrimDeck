using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BrimDeck;

internal static class ThirdPartyPageChecks
{
    internal static int Run()
    {
        var root = Directory.CreateTempSubdirectory("brimdeck-third-party-desktop-").FullName;
        string consumer = File.ReadAllText(Path.Combine(Environment.CurrentDirectory, ".artifacts/third-party-consumer-path.txt")).Trim();
        string archive = Path.Combine(consumer, "counter.brimplugin");
        var app = new App(Path.Combine(root, "data"), Path.Combine(root, "install"), Guid.NewGuid().ToString("N")) { Offline = true };
        app.InitializeComponent();
        bool failed = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            Window? first = null, second = null;
            try
            {
                while (app.Plugins is null) await Task.Delay(20, timeout.Token);
                await Task.Delay(100, timeout.Token);
                app.ShowPluginManager();
                Check(app.Windows.OfType<SettingsWindow>().Any(window => Walk(window).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "settings.plugins.import")), "management exposes install from file");
                var preview = app.PreviewExternalPackage(archive);
                await app.ImportExternalPackageAsync(archive, preview.Digest);
                Check(app.Plugins.Plugins.Count(p => p.Id == "example.counter") == 1, "unknown package has one runtime record");
                foreach (var shell in app.Windows.OfType<RegisteredPanelWindow>()) shell.SetExpanded(false);
                app.ShowExternalPage("example.counter.page", "input");
                var panel = app.Windows.OfType<RegisteredPanelWindow>().Single(window => window.Expanded);
                var navigation = (BrimDeck.Core.PanelInteraction)typeof(RegisteredPanelWindow)
                    .GetField("_interaction", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(panel)!;
                Check(navigation.HotkeyPinned, "command navigation uses the explicit keyboard opening policy");
                await Task.Delay(1500, timeout.Token);
                Check(panel.Expanded && Walk(panel).OfType<ExternalPluginPage>().Any(), "command navigation keeps the actual panel open away from the pointer");
                var session = app.Plugins.GetPackageProvider<BrimDeck.PluginHost.ExternalPluginSession>("example.counter")!;
                int appended = 0;
                session.StateReceived += message =>
                {
                    if (message.Payload is System.Text.Json.Nodes.JsonArray changes)
                        Interlocked.Add(ref appended, changes.OfType<System.Text.Json.Nodes.JsonObject>().Count(change => change["append"]?.GetValue<bool>() == true));
                };
                var page1 = new ExternalPluginPage(session, "example.counter.page");
                var page2 = new ExternalPluginPage(session, "example.counter.page");
                first = new Window { Title = "Third party input", Width = 620, Height = 360, Content = page1 };
                second = new Window { Title = "Third party output", Width = 620, Height = 360, Content = page2 };
                first.Show(); second.Show();
                await Wait(() => page1.Ready && page2.Ready, timeout.Token);
                var status = (TextBlock)typeof(ExternalPluginPage).GetMethod("Create", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(page1, [new BrimDeck.PluginSdk.PluginControl { Id = "accessible-status", Kind = "status", Value = "Ready" }])!;
                var statusPeer = new System.Windows.Automation.Peers.TextBlockAutomationPeer(status);
                Check(statusPeer.GetName() == "Ready", "status accessibility exposes initial visible text");
                typeof(ExternalPluginPage).GetMethod("SetValue", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(FrameworkElement), typeof(string), typeof(bool)])!
                    .Invoke(page1, [status, "Connected", false]);
                Check(statusPeer.GetName() == "Connected", "status accessibility follows streamed visible text");
                var input = Walk(page1).OfType<TextBox>().Single(box => AutomationProperties.GetAutomationId(box) == "input");
                input.Text = "retained input";
                await Task.Delay(100, timeout.Token);
                first.Activate(); input.Focus(); input.Select(2, 5);
                var button = Walk(page2).OfType<Button>().Single();
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Wait(() => Walk(page2).OfType<TextBox>().Any(box => box.IsReadOnly && box.Text.Contains("1")), timeout.Token);
                Check(input.Text == "retained input" && input.SelectionStart == 2 && input.SelectionLength == 5 && input.IsKeyboardFocused, "other page updates preserve input text, focus and selection");
                Check(appended >= 2, "page consumes multiple streamed append updates");
                first.Hide(); first.Show();
                await Task.Delay(100, timeout.Token);
                Check(input.Text == "retained input", "hide and reopen retain page model");
                await app.SetPluginEnabled("example.counter", false);
                Check(!app.Plugins.Contributions.Any(item => item.PluginId == "example.counter"), "disable withdraws external entrances");
                Check(!page1.IsEnabled && !page2.IsEnabled, "retired page controls stop accepting requests");
            }
            catch (Exception error) { Console.Error.WriteLine(error); failed = true; }
            finally { first?.Close(); second?.Close(); app.ExitApplication(); }
        });
        app.Run();
        return failed || timeout.IsCancellationRequested ? 1 : 0;
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }
    private static async Task Wait(Func<bool> condition, CancellationToken cancellation)
    { while (!condition()) await Task.Delay(20, cancellation); }
    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Walk(child)) yield return descendant;
    }
}
