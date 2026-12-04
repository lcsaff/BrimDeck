using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using PathShape = System.Windows.Shapes.Path;

internal static partial class OfficialHostChecks
{
    private const string CachedQuotaName = "Cached quota fixture";
    private const string LiveQuotaName = "Live quota fixture";
    private static readonly DateTimeOffset QuotaReadAt = DateTimeOffset.Now.AddMinutes(-30);

    private static void SeedCompactQuota(DeckSettings settings, string data)
    {
        settings.Animations = false;
        settings.Maximized = settings.Borderless = settings.Exclusive = settings.Occupied = WindowBehavior.Normal;
        settings.Style = CompactStyle.Notch;
        settings.NotchEdge = ScreenEdge.Top;
        settings.NotchSummary = settings.CapsuleSummary = true;
        settings.NotchAutoWidth = settings.CapsuleAutoWidth = true;
        settings.UsageAutoSync = false;
        settings.QuotaRingRemaining = false;
        settings.Apps =
        [
            new() { DisplayName = CachedQuotaName, QuotaSource = ProviderId.Claude },
            new() { DisplayName = LiveQuotaName, QuotaSource = ProviderId.Custom,
                Script = "function fetchUsage() { return [{title:'Fixture refresh', percent:37}]; }" }
        ];
        var cached = new ProviderSnapshot(ProviderId.Claude)
        {
            Quotas = [new("Fixture short", 25, null), new("Fixture long", 75, null)]
        };
        if (!new UsageLastSeen(Path.Combine(data, UsageLastSeen.FileName), () => QuotaReadAt).Save([cached], settings))
            throw new InvalidOperationException("Could not seed the compact quota cache.");
    }

    private static async Task CheckCompactQuota(App app, RegisteredPanelWindow panel, Action<string, bool> check)
    {
        var host = Descendants(panel).OfType<Grid>().Single(grid => grid.Name == "Compact");
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var shell = typeof(RegisteredPanelWindow).GetField("_shell", privateInstance)!.GetValue(panel)!;
        var pendingEdge = typeof(RegisteredPanelShell).GetField("_pendingEdge", privateInstance)!;
        var layout = app.Settings.Copy();

        IEnumerable<Grid> Dials(string name) => Descendants(host).OfType<Grid>()
            .Where(dial => dial.ToolTip is string tip && tip.StartsWith(name + " · ", StringComparison.Ordinal));

        bool HasRoom(Grid dial)
        {
            var viewport = Descendants(host).OfType<CompactViewport>()
                .LastOrDefault(candidate => candidate.IsAncestorOf(dial));
            if (viewport is not { IsVisible: true } || !dial.IsVisible || host.Opacity <= 0) return false;
            var slot = LayoutInformation.GetLayoutSlot(viewport);
            var bounds = dial.TransformToAncestor(host).TransformBounds(new Rect(dial.RenderSize));
            bounds.Intersect(new Rect(host.RenderSize));
            bool fits = slot.Width >= dial.Width && slot.Height >= dial.Height
                && bounds.Width >= dial.Width - 1 && bounds.Height >= dial.Height - 1;
            if (!fits) Console.WriteLine($"Layout: dial={dial.Width}x{dial.Height}, host={host.RenderSize}, slot={slot}, visible={bounds}");
            return fits;
        }

        async Task Settle()
        {
            // The native host waits three composition frames before moving to another edge.
            long deadline = Environment.TickCount64 + 2500;
            while (pendingEdge.GetValue(shell) is not null && Environment.TickCount64 < deadline)
                await Task.Delay(10);
            if (pendingEdge.GetValue(shell) is not null)
                throw new InvalidOperationException("The compact host did not finish transferring to its new edge.");
            await panel.Dispatcher.InvokeAsync(panel.UpdateLayout, DispatcherPriority.ApplicationIdle);
        }

        (CompactStyle Style, ScreenEdge Edge)[] shapes =
            [(CompactStyle.Notch, ScreenEdge.Left), (CompactStyle.Notch, ScreenEdge.Top), (CompactStyle.Capsule, ScreenEdge.Top)];
        foreach (var (style, edge) in shapes)
        {
            foreach (var rings in Enum.GetValues<QuotaRingStyle>())
            {
                layout.Style = style;
                layout.NotchEdge = edge;
                layout.QuotaRingStyle = rings;
                app.UpdateSettings(layout.Copy());
                panel.SetExpanded(false);
                await Settle();
                var cached = Dials(CachedQuotaName).Single();
                string compositor = edge == ScreenEdge.Left ? "CompactColumnPanel" : "CompactRowPanel";
                check($"{style}/{edge}/{rings} allocates visible host space to both quota entries",
                    panel.RenderStyle == style && host.Children[0].GetType().Name == compositor
                    && HasRoom(cached) && Dials(LiveQuotaName).Any(HasRoom));
                check($"{style}/{edge}/{rings} draws the cached shares and shows their read time",
                    cached.Children.OfType<PathShape>().Count() == (rings == QuotaRingStyle.Single ? 2 : 4)
                    && cached.Opacity == UsageLastSeen.Dimmed
                    && ((string)cached.ToolTip).EndsWith(UsageLastSeen.Label(QuotaReadAt, DateTimeOffset.Now), StringComparison.Ordinal));
            }
            bool capsule = style == CompactStyle.Capsule;
            if (capsule) layout.CapsuleSummary = false; else layout.NotchSummary = false;
            app.UpdateSettings(layout.Copy());
            await Settle();
            check($"{style}/{edge} hides the quota contribution", !Dials(CachedQuotaName).Any() && !Dials(LiveQuotaName).Any());
            if (capsule) layout.CapsuleSummary = true; else layout.NotchSummary = true;
            app.UpdateSettings(layout.Copy());
            await Settle();
            check($"{style}/{edge} restores the quota contribution", Dials(CachedQuotaName).Any(HasRoom));
        }

        layout.Style = CompactStyle.Notch;
        layout.NotchEdge = ScreenEdge.Left;
        layout.QuotaRingStyle = QuotaRingStyle.Nested;
        app.UpdateSettings(layout.Copy());
        await Settle();
        // Run the real collector with only the local script enabled in its input settings.
        var refreshSettings = layout.Copy();
        refreshSettings.Apps[0].Enabled = false;
        var package = app.Plugins!.GetPackageProvider<IOfficialPlugin>("brimdeck.usage")!;
        var collect = package.GetType().GetMethod("CollectAsync")!;
        await (Task)collect.Invoke(package, [refreshSettings, null, null, false])!;
        foreach (var (style, edge) in shapes)
        {
            if (layout.Style != style || layout.NotchEdge != edge)
            {
                layout.Style = style;
                layout.NotchEdge = edge;
                app.UpdateSettings(layout.Copy());
            }
            await Settle();
            var fresh = Dials(LiveQuotaName).Single();
            check($"{style}/{edge} keeps quota dials in allocated host space after refresh and shows the new reading",
                HasRoom(fresh) && HasRoom(Dials(CachedQuotaName).Single()) && fresh.Opacity == 1
                && ((string)fresh.ToolTip).Contains("37%", StringComparison.Ordinal));
        }
    }
}
