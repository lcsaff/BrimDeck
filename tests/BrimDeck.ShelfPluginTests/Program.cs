using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using BrimDeck.Sync;
using BrimDeck.Transfer;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

internal static class Program
{
    private static int _checks;
    private static void Check(bool result, string name)
    {
        if (!result) throw new InvalidOperationException(name);
        Console.WriteLine(name); _checks++;
    }
    private sealed class Settings : IPluginSettingsStore
    {
        public JsonNode? Read(string pluginId, string? profileId) => null;
        public void Write(string pluginId, string? profileId, JsonNode? value) { }
    }
    private sealed class ClipboardFixture : IShelfPlatform
    {
        public int Open, Pasted;
        public DataObject? Value;
        public Action<ClipCopy>? Changed;
        public IClipboardListener Listen(Action<ClipCopy> copied, Func<string, bool> excluded)
        {
            Open++;
            Changed = copy => { if (!excluded(copy.Source)) copied(copy); };
            return new Listener(() => { Changed = null; Open--; });
        }
        private sealed class Listener(Action close) : IClipboardListener
        {
            public void IgnoreCurrent() { }
            public void Dispose() => close();
        }
        public bool Put(DataObject data) { Value = data; return true; }
        public void Paste(nint target, Action<PasteResult> done) { Pasted++; done(PasteResult.Pasted); }
        public bool ReleaseFileIcons() => false;
        public void Dispose() { }
    }
    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.InvokeAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("BrimDeck-shelf-sync-");
            try
            {
                await Run(directory.FullName);
                Console.WriteLine($"{_checks} checks passed");
                app.Shutdown();
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            finally { directory.Delete(true); }
        });
        return app.Run();
    }
    private static async Task Run(string directory)
    {
        string root = Environment.CurrentDirectory;
        while (!File.Exists(Path.Combine(root, "BrimDeck.sln"))) root = Directory.GetParent(root)!.FullName;
        PluginDefinition Define(string id, Func<IOfficialPlugin> create)
        {
            var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(root, "plugins", id, "plugin.json")),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            return new(manifest, create);
        }
        await using var runtime = new PluginRuntime(new(1,4,0), new Settings(), SynchronizationContext.Current);
        runtime.Load([Define("brimdeck.shelf", () => new ShelfPlugin()), Define("brimdeck.sync", () => new ClipboardSyncPlugin())]);
        var preferences = new DeckSettings { ClipboardPage = false, ClipboardRecord = true, ClipboardKeepHistory = true, ClipboardExcluded = ["Excluded"] };
        var platform = new ClipboardFixture();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var shelfEnvironment = new ShelfEnvironment(directory, dispatcher, () => preferences, () => platform, () => false, false) { Listen = platform.Listen };
        var shelf = runtime.GetProvider<IShelfDesktop>("brimdeck.shelf.storage")!.Bind(shelfEnvironment);
        var syncEnvironment = new ClipboardSyncEnvironment(directory, dispatcher, () => preferences, shelf, () => 0);
        var sync = runtime.GetProvider<IClipboardSyncDesktop>("brimdeck.sync.transport")!.Bind(syncEnvironment);
        await runtime.SetEnabledAsync("brimdeck.sync", false);
        Check(shelf.Watching && platform.Open == 1, "Local recording follows its switch while the page is hidden");
        platform.Changed!(new("excluded text", "", "", null, 0, 0, "Excluded"));
        platform.Changed(new("local text", "<b>local text</b>", "", null, 0, 0, "Fixture"));
        var clip = shelf.Data.Clips.Single();
        Check(clip.Text == "local text" && shelf.ClipData(clip).GetDataPresent(DataFormats.Html), "Local text and rich formats remain available with sync off");
        string file = Path.Combine(directory, "fixture.txt");
        File.WriteAllText(file, "fixture");
        var drop = ShelfFormats.FileData([file]);
        shelf.AddFiles((string[])drop.GetData(DataFormats.FileDrop)!, null);
        Check(shelf.Data.Files.Single().Path == file, "Local file drop remains available with sync off");
        PasteResult? result = null;
        shelf.Paste(shelf.ClipData(clip), p => result = p);
        Check(result == PasteResult.Pasted && platform.Value?.GetText() == "local text" && platform.Pasted == 1,
            "Local paste passes the selected data to its Windows adapter with sync off");
        var font = new FontFamily("Segoe UI");
        var request = new DesktopViewRequest(new(), 1, PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!), false, null, (c, _) => c, font, _ => font);
        var factory = runtime.GetProvider<IDesktopViewFactory>("brimdeck.shelf.page")!;
        var splitView = (DockPanel)factory.CreateView("brimdeck.shelf.page", request)!;
        Check(splitView.Children[1] is Grid split && split.Children.OfType<ListBox>().Count() == 2,
            "The default Shelf arrangement exposes both local lists side by side");
        request.Options[nameof(DeckSettings.ShelfArrangement)] = (int)ShelfArrangement.Stacked;
        var view = (DockPanel)factory.CreateView("brimdeck.shelf.page", request)!;
        var tools = (WrapPanel)view.Children[0];
        var cards = (Grid)view.Children[1];
        var entries = cards.Children.OfType<Border>().Select(card => (DockPanel)card.Child)
            .SelectMany(body => body.Children.OfType<ListBox>()).Single(list => list.SelectionMode != SelectionMode.Extended);
        var window = new Window { Width = 390, Height = 250, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = view };
        window.Show(); window.UpdateLayout();
        var filter = tools.Children.OfType<TextBox>().Single();
        filter.Text = "unmatched"; Check(entries.Items.Count == 0, "The independent page filters its clipboard without modifying stored records");
        filter.Text = ""; entries.SelectedIndex = 0;
        tools.Children.OfType<Button>().Single(b => Equals(b.Content, Loc.T("常用", "Favorite"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(clip.Categories.Contains(ShelfData.Favorites), "The independent page edits the same stored favorite as the original panel");
        var fileCard = cards.Children.OfType<Border>().Select(card => (DockPanel)card.Child)
            .Single(body => body.Children.OfType<ListBox>().Any(list => list.SelectionMode == SelectionMode.Extended));
        fileCard.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        var fileList = fileCard.Children.OfType<ListBox>().Single();
        Check(fileList.IsVisible && !entries.IsVisible, "Selecting the rear card brings the file list forward");
        fileList.SelectedIndex = 0;
        tools.Children.OfType<Button>().Single(b => Equals(b.Content, Loc.T("粘贴", "Paste"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(platform.Value?.GetData(DataFormats.FileDrop) is string[] pastedPaths && pastedPaths.Single() == file,
            "The standalone file page sends a Windows file drop through the shared paste adapter");
        window.Close();
        await runtime.SetEnabledAsync("brimdeck.sync", true);
        sync = runtime.GetProvider<IClipboardSyncDesktop>("brimdeck.sync.transport")!.Bind(syncEnvironment);
        // A peer endpoint owned by this test. The TCP connection remains open mid-handshake until the dependency stops.
        var address = LanClipboardLink.LocalAddresses().First();
        using var listener = new TcpListener(address, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var peer = new LanClipboardPeer(address.ToString(), endpoint.Port, RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32), null) { DeviceName = "Fixture peer" };
        sync.SetLanPeer(peer);
        string accountFile = Path.Combine(sync.Folder, "accounts.dat");
        var pairBytes = File.ReadAllBytes(accountFile);
        preferences.LanClipboardSync = true;
        sync.Apply();
        using var waiting = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(7));
        Check(platform.Open == 1, "History and a connecting sync session share one OS listener");
        await runtime.SetEnabledAsync("brimdeck.shelf", false);
        var info = runtime.Plugins.Single(plugin => plugin.Id == "brimdeck.sync");
        Check(info.Status == PluginStatus.Unavailable && info.Error?.Contains("brimdeck.shelf") == true && platform.Open == 0,
            "Removing the shelf stops the in-flight sync, removes its listener and explains the dependency");
        Check(File.ReadAllBytes(accountFile).SequenceEqual(pairBytes), "An interrupted session retains its encrypted pairing file");
        preferences.LanClipboardSync = false;
        await runtime.SetEnabledAsync("brimdeck.shelf", true);
        shelf = runtime.GetProvider<IShelfDesktop>("brimdeck.shelf.storage")!.Bind(shelfEnvironment with { Resume = true });
        sync = runtime.GetProvider<IClipboardSyncDesktop>("brimdeck.sync.transport")!.Bind(syncEnvironment with { Shelf = shelf });
        Check(sync.LanPeer is { } retained && retained.Key.SequenceEqual(peer.Key) && retained.DeviceName == peer.DeviceName
            && shelf.Data.Clips.Single().Text == "local text" && shelf.Data.Files.Single().Path == file,
            "Reactivation retains the trusted peer, clipboard and files");
        await runtime.SetEnabledAsync("brimdeck.shelf", false);
        Check(platform.Open == 0, "Repeated deactivation releases the last listener");
    }
}
