using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BrimDeck;

internal static class ThirdPartyPageChecks
{
    internal static int Run(bool managementOnly = false, string? builtHost = null)
    {
        var root = Directory.CreateTempSubdirectory("brimdeck-third-party-desktop-").FullName;
        string consumer = File.ReadAllText(Path.Combine(Environment.CurrentDirectory, ".artifacts/third-party-consumer-path.txt")).Trim();
        string archive = Path.Combine(consumer, "counter.brimplugin");
        string data = Path.Combine(root, "data"), install = Path.Combine(root, "install");
        if (builtHost is not null)
        {
            foreach (string source in Directory.EnumerateFiles(Path.Combine(builtHost, "plugins"), "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(install, "plugins", Path.GetRelativePath(Path.Combine(builtHost, "plugins"), source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(source, target);
            }
            var store = new BrimDeck.Core.SettingsStore(data, "1.4.0-alpha.2");
            var settings = store.Load();
            foreach (string id in File.ReadAllLines("plugins/official.txt").Where(id => id.StartsWith("brimdeck."))) settings.SetPluginEnabled(id.Trim(), true);
            store.Save(settings);
        }
        var app = new App(data, install, Guid.NewGuid().ToString("N")) { Offline = true };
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
                var settingsWindow = app.Windows.OfType<SettingsWindow>().Single();
                settingsWindow.OpenSettingsRoute("settings.plugins", null);
                var packageRows = Walk(settingsWindow).OfType<StackPanel>().Single(panel => AutomationProperties.GetAutomationId(panel) == "settings.plugins.list");
                var contributionIds = app.Plugins.Contributions.Select(item => item.Contribution.Id).ToHashSet(StringComparer.Ordinal);
                Check(!Walk(packageRows).OfType<Button>().Any(button => contributionIds.Contains(AutomationProperties.GetAutomationId(button)))
                    && !Walk(packageRows).OfType<TextBox>().Any(), "management contains only package lifecycle controls, without contribution actions or settings editors");
                if (builtHost is not null)
                {
                    foreach (string id in File.ReadAllLines("plugins/official.txt").Where(id => id.StartsWith("brimdeck.")))
                    {
                        Check(app.Plugins.Plugins.Any(plugin => plugin.Id == id.Trim() && plugin.Status == BrimDeck.PluginHost.PluginStatus.Active), "official plugin is active during management audit: " + id.Trim());
                        Check(Walk(packageRows).OfType<CheckBox>().Any(box => AutomationProperties.GetAutomationId(box) == id.Trim()), "management retains lifecycle controls for " + id.Trim());
                    }
                    foreach (var registration in app.Plugins.Contributions.Where(item => item.Contribution.Kind == BrimDeck.PluginContracts.ContributionKind.Settings).ToArray())
                        Check(settingsWindow.OpenSettingsRoute(registration.Contribution.Id, null), "settings route remains available for " + registration.Contribution.Id);
                }
                Check(settingsWindow.OpenSettingsRoute("example.counter.settings", null), "plugin settings remain independently navigable");
                await Wait(() => Walk(settingsWindow).OfType<ExternalPluginPage>().Any(page => page.Ready), timeout.Token);
                Check(Walk(settingsWindow).OfType<TextBox>().Any(box => AutomationProperties.GetAutomationId(box) == "label"), "plugin settings fields live on the plugin settings page");
                settingsWindow.Close();
                if (managementOnly) return;
                var credentials = (BrimDeck.PluginHost.IExternalCredentialTransactions)Activator.CreateInstance(
                    typeof(App).GetNestedType("DesktopExternalServices", System.Reflection.BindingFlags.NonPublic)!, [app])!;
                credentials.RestoreCredentials("example.counter", null);
                Check(credentials.CaptureCredentials("example.counter") is null, "update restores an absent credential snapshot without an existing data directory");
                var encrypted = credentials.PrepareCredentials("example.other", null, new Dictionary<string, string?> { ["test-key"] = "synthetic-credential" });
                credentials.RestoreCredentials("example.other", encrypted);
                credentials.RestoreCredentials("example.counter", encrypted);
                credentials.RestoreCredentials("example.counter", null);
                credentials.RestoreCredentials("example.counter", null);
                Check(credentials.CaptureCredentials("example.counter") is null &&
                    System.Text.Json.Nodes.JsonNode.DeepEquals(encrypted, credentials.CaptureCredentials("example.other")), "credential cleanup is idempotent and preserves another package's encrypted snapshot");
                foreach (var shell in app.Windows.OfType<RegisteredPanelWindow>()) shell.SetExpanded(false);
                app.ShowExternalPage("example.counter.page", "input");
                var panel = app.Windows.OfType<RegisteredPanelWindow>().Single(window => window.Expanded);
                var navigation = (BrimDeck.Core.PanelInteraction)typeof(RegisteredPanelWindow)
                    .GetField("_interaction", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(panel)!;
                Check(navigation.HotkeyPinned, "command navigation uses the explicit keyboard opening policy");
                await Task.Delay(1500, timeout.Token);
                Check(panel.Expanded && Walk(panel).OfType<ExternalPluginPage>().Any(), "command navigation keeps the actual panel open away from the pointer");
                var originalPage = Walk(panel).OfType<ExternalPluginPage>().Single();
                await Wait(() => originalPage.Ready, timeout.Token);
                Walk(originalPage).OfType<TextBox>().Single(box => AutomationProperties.GetAutomationId(box) == "input").Text = "retained across settings refresh";
                await Task.Delay(100, timeout.Token);
                await app.Plugins.ExecuteAsync("example.counter.increment");
                var refreshedPage = Walk(panel).OfType<ExternalPluginPage>().Single();
                await Wait(() => refreshedPage.Ready, timeout.Token);
                Check(ReferenceEquals(originalPage, refreshedPage) && Walk(refreshedPage).OfType<TextBox>().Any(box => box.Text == "retained across settings refresh"), "host settings refresh preserves the plugin page instance and model");
                panel.SetSuppressed(true);
                var escape = (BrimDeck.Native.EscapeDismissal)typeof(RegisteredPanelWindow)
                    .GetField("_escape", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(panel)!;
                Check(!escape.IsEnabled, "temporary suppression releases the global Escape reservation");
                await Task.Delay(100, timeout.Token);
                panel.SetSuppressed(false);
                app.ShowExternalPage("example.counter.page", "input");
                var reopenedPage = Walk(panel).OfType<ExternalPluginPage>().Single();
                await Wait(() => reopenedPage.Ready, timeout.Token);
                Check(ReferenceEquals(refreshedPage, reopenedPage) && Walk(reopenedPage).OfType<TextBox>().Any(box => box.Text == "retained across settings refresh"), "temporary fullscreen suppression preserves the plugin page instance and model");
                typeof(RegisteredPanelWindow).GetField("_screenContext", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .SetValue(panel, BrimDeck.Core.ScreenContext.Borderless);
                typeof(RegisteredPanelWindow).GetMethod("ApplyScreenBehavior", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(panel, null);
                app.ShowExternalPage("example.counter.page", "input");
                Check(panel.Expanded, "explicit page navigation refreshes a stale fullscreen context");
                panel.TakeHotkeyKeyboard();
                RendererDesktopHarness.Activate(panel, Walk(panel).OfType<TextBox>().FirstOrDefault());
                var native = (BrimDeck.Native.WindowsHost)typeof(RegisteredPanelWindow).GetField("_windowsHost", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(panel)!;
                var panelHandle = new System.Windows.Interop.WindowInteropHelper(panel).Handle;
                await Wait(() => (IntPtr)typeof(BrimDeck.Native.WindowsHost).GetMethod("GetForegroundWindow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null)! == panelHandle, timeout.Token);
                typeof(BrimDeck.Native.WindowsHost).GetProperty("Current")!.SetValue(native, BrimDeck.Core.ScreenContext.Borderless);
                typeof(BrimDeck.Native.WindowsHost).GetField("_taken", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(native, BrimDeck.Core.ScreenContext.Desktop);
                Check(native.DetectNow() == BrimDeck.Core.ScreenContext.Desktop, "keyboard ownership preserves the most recently detected screen context");
                panel.SetExpanded(false);
                var session = app.Plugins.GetPackageProvider<BrimDeck.PluginHost.ExternalPluginSession>("example.counter")!;
                int appended = 0;
                session.StateReceived += message =>
                {
                    if (message.Payload is System.Text.Json.Nodes.JsonArray changes)
                        Interlocked.Add(ref appended, changes.OfType<System.Text.Json.Nodes.JsonObject>().Count(change => change["append"]?.GetValue<bool>() == true));
                };
                var page1 = new ExternalPluginPage(session, "example.counter.page");
                var page2 = new ExternalPluginPage(session, "example.counter.page");
                string firstInstance = (string)typeof(ExternalPluginPage).GetField("_instance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(page1)!;
                int firstStates = 0;
                session.StateReceived += message => { if (message.PageInstanceId == firstInstance) Interlocked.Increment(ref firstStates); };
                first = new Window { Title = "Third party input", Width = 620, Height = 360, Content = page1 };
                second = new Window { Title = "Third party output", Width = 620, Height = 360, Content = page2 };
                var pendingSnapshot = (SemaphoreSlim)typeof(BrimDeck.PluginHost.ExternalPluginSession).GetField("_writes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(session)!;
                await pendingSnapshot.WaitAsync(timeout.Token);
                try
                {
                    second.Show(); first.Show();
                    await Wait(() => first.IsLoaded && second.IsLoaded, timeout.Token);
                    first.Activate();
                    var initialInput = Walk(page1).OfType<TextBox>().Single(box => AutomationProperties.GetAutomationId(box) == "input");
                    RendererDesktopHarness.Activate(first, initialInput);
                    await Wait(() => first.IsActive && initialInput.IsKeyboardFocused, timeout.Token);
                    Check(initialInput.IsKeyboardFocused && !page1.Ready, "input acquires real focus while its first snapshot is pending");
                }
                finally { pendingSnapshot.Release(); }
                await Wait(() => page1.Ready && page2.Ready, timeout.Token);
                var focusDeadline = DateTime.UtcNow.AddSeconds(2);
                while (Volatile.Read(ref firstStates) < 2 && DateTime.UtcNow < focusDeadline) await Task.Delay(20, timeout.Token);
                Check(Volatile.Read(ref firstStates) >= 2, "focus acquired during the initial snapshot is reported after the page is ready");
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
                RendererDesktopHarness.Activate(first, input);
                await Wait(() => input.IsKeyboardFocused, timeout.Token);
                input.Select(2, 5);
                var button = Walk(page2).OfType<Button>().Single();
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Wait(() => appended >= 2 && Walk(page2).OfType<TextBox>().Any(box => box.IsReadOnly && box.Text.Contains("2")), timeout.Token);
                Console.WriteLine($"Input state before isolation assertion: text={input.Text}, start={input.SelectionStart}, length={input.SelectionLength}, focused={input.IsKeyboardFocused}, active={first.IsActive}, focus={System.Windows.Input.Keyboard.FocusedElement}");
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
