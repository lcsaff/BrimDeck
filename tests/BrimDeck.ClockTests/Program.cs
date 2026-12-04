using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Clock;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        _ = new Application();
        using var runtime = new PluginRuntime(new Version(1, 4, 0), new NoSettings());
        const string compact = "brimdeck.clock.compact";
        runtime.Load([new(new("brimdeck.clock", "1.0.0", "1.4.0", "1.4.0", "BrimDeck.Clock.dll",
            "BrimDeck.Clock.ClockPlugin", [compact, "brimdeck.clock.settings"], []), () => new ClockPlugin())]);
        var factory = runtime.GetProvider<IDesktopViewFactory>(compact) ?? throw new Exception("Clock did not activate.");
        if (runtime.Contributions.Any(c => c.Contribution.Kind == ContributionKind.Page)) throw new Exception("Clock registered a page.");
        var palette = PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var preferences = runtime.GetProvider<IThemePreferencesProvider>(compact)!.ThemePreferences;
        var model = new DeckSettings { ClockStyle = ClockStyle.Neon };
        var choices = new ThemeChoices();
        preferences.Capture(model, choices);
        model.ClockStyle = ClockStyle.Minimal;
        if (preferences.GetType().Assembly != typeof(ClockPlugin).Assembly || typeof(DeckSettings).Assembly.GetType(preferences.GetType().FullName!) != null ||
            !preferences.Restore(model, choices) ||
            model.ClockStyle != ClockStyle.Neon || choices.Contains(nameof(ThemeChoices.Apps)) || model.PluginGlobals.Count != 0)
            throw new Exception("The clock package must restore only its own theme preferences.");
        var font = new FontFamily("Segoe UI");
        var request = new DesktopViewRequest(new(), 1, palette, false, null, (c, _) => c, font, _ => font, new DateTime(2026, 12, 2, 14, 32, 08));
        byte[] Render(DesktopViewRequest input)
        {
            var face = factory.CreateView(compact, input) ?? throw new Exception("Missing registered view.");
            face.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = face.DesiredSize;
            face.Arrange(new Rect(size));
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(face);
            byte[] pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            if (pixels.All(p => p == 0)) throw new Exception("Empty clock face.");
            return pixels;
        }
        foreach (var style in Enum.GetValues<ClockStyle>())
        {
            var options = new JsonObject { ["ClockStyle"] = (int)style, ["ClockDate"] = true, ["ClockSeconds"] = true, ["ClockColor"] = (int)ClockColor.Cover };
            var input = request with { Options = options };
            var fallback = Render(input);
            if (fallback.SequenceEqual(Render(input with { CoverColor = Colors.Magenta }))) throw new Exception($"Cover color ignored for {style}.");
            options["ClockColor"] = (int)ClockColor.White;
            if (!fallback.SequenceEqual(Render(input))) throw new Exception($"Unexpected cover color fallback for {style}.");
            options["Clock24Hour"] = false;
            if (fallback.SequenceEqual(Render(input))) throw new Exception($"12-hour preview ignored for {style}.");
        }
        var cover = new CoverSource();
        var live = factory.CreateView(compact, request with
        {
            Options = new() { ["ClockColor"] = (int)ClockColor.Cover }, PreviewTime = null, CoverSource = cover
        }) ?? throw new Exception("Missing live clock.");
        var window = new Window { Content = live, SizeToContent = SizeToContent.WidthAndHeight, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        if (cover.Listener is null) throw new Exception("Visible clock did not subscribe to cover color.");
        byte[] Frame()
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(live.ActualWidth), (int)Math.Ceiling(live.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(live);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            return pixels;
        }
        var withoutCover = Frame();
        cover.Listener(Colors.Magenta);
        if (Frame().SequenceEqual(withoutCover)) throw new Exception("The live clock ignored a changed cover color.");
        cover.Listener(null);
        if (!Frame().SequenceEqual(withoutCover)) throw new Exception("Removing the cover did not restore the clock theme color.");
        window.Close();
        if (cover.Listener is not null) throw new Exception("The unloaded clock kept its cover subscription.");
        runtime.SetEnabled("brimdeck.clock", false);
        if (runtime.GetProviders<IThemePreferencesProvider>().Count != 0) throw new Exception("The disabled clock still participates in theme changes.");
        if (runtime.GetProvider<IDesktopViewFactory>(compact) != null || factory.CreateView(compact, request) != null)
            throw new Exception("Disabled clock created a view.");
        Console.WriteLine("Clock-only activation and all clock styles passed preview, time-format, cover color and disable checks.");
    }

    private sealed class CoverSource : IDesktopCoverSource, IDisposable
    {
        public Action<Color?>? Listener { get; private set; }
        public Color? CurrentColor(DesktopViewRequest request) => null;
        public IDisposable WatchColor(DesktopViewRequest request, Action<Color?> changed)
        {
            Listener = changed;
            return this;
        }
        public void Dispose() => Listener = null;
    }

    private sealed class NoSettings : IPluginSettingsStore
    {
        public JsonNode? Read(string pluginId, string? profileId) => null;
        public void Write(string pluginId, string? profileId, JsonNode? value) => throw new NotSupportedException();
    }
}
