using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;
using static CustomPluginViewChecks;
using static RendererDesktopHarness;
using GlyphPath = System.Windows.Shapes.Path;

internal static class ExternalNavigationIconChecks
{
    internal static int Run(string plugin, string comparison, string output, bool expectIcon = true) => RendererDesktopHarness.Run(output, async (app, panel, token) =>
    {
        const string pageId = "hymt2.translator.page";
        const string comparisonPage = "example.counter.page";
        foreach (var archive in new[] { plugin, comparison })
        {
            var preview = app.PreviewExternalPackage(archive);
            await app.ImportExternalPackageAsync(archive, preview.Digest);
        }
        if (expectIcon) Check(ReadNavigationIcon(app, pageId) == "languages", "installed Hy-MT2 manifest retains the navigation icon");
        Check((await app.Plugins!.ExecuteAsync("hymt2.translator.open")).Success, "normal Hy-MT2 package starts and opens its expanded page");
        HoldExpandedPanel(panel);
        await Until(() => Walk(panel).OfType<ExternalPluginPage>().Any(page => page.Ready), token);

        Button Tab(string id) => Walk(panel).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "panel.page." + id);
        foreach (var theme in new[] { "light", "dark" })
        {
            app.Settings.PanelTheme = theme;
            panel.Refresh();
            var look = Field<PanelLook>(panel, "_look");
            Check(look.ShownTheme.Id == theme, $"host applies {theme} panel theme");
            foreach (bool selected in new[] { true, false })
            {
                Tab(selected ? pageId : comparisonPage).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                HoldExpandedPanel(panel);
                await panel.Dispatcher.InvokeAsync(() => panel.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle, token);
                // Let the resized transparent window reach the desktop compositor before sampling pixels.
                await Task.Delay(400, token);
                var button = Tab(pageId);
                string state = $"{theme}-{(selected ? "selected" : "unselected")}";
                if (expectIcon)
                {
                    var box = (Viewbox)button.Content;
                    var glyph = (GlyphPath)((Canvas)box.Child).Children[0];
                    Check(box.ActualWidth == 16 && box.ActualHeight == 16 && glyph.Data.Bounds.Width == 12,
                        $"{state}: translation glyph occupies a 16 DIP viewport");
                    var expected = (Color)ColorConverter.ConvertFromString(selected ? look.Primary : look.Secondary);
                    Check(glyph.Stroke is SolidColorBrush ink && ink.Color == expected && Equals(glyph.Stroke, button.Foreground),
                        $"{state}: translation glyph uses the standard tab foreground {expected}");
                }
                else Check(button.Content is TextBlock { Text: "·" }, $"{state}: the previous host shows the dot for Hy-MT2");
                Check(Tab(comparisonPage).Content is TextBlock { Text: "·" }, $"{state}: the undeclared comparison tab uses the dot");
                Capture(panel, Path.Combine(output, state + ".png"));
            }
        }
        File.WriteAllText(Path.Combine(output, "dpi.txt"), Dpi(panel).ToString());
    });

    private static string? ReadNavigationIcon(App app, string pageId)
        => app.ExternalManifest("hymt2.translator")?.Contributions.Single(item => item.Id == pageId).NavigationIcon;
}
