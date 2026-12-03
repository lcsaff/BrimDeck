using System.Windows;
using BrimDeck.Core;
using BrimDeck.Native;
using System.Text.Json.Nodes;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private bool _settingsPreview, _settingsPreviewExpanded, _previewWasExpanded, _previewWasPinned;
    private Point? _previewExpansionPointer;
    private (string Plugin, JsonObject Patch)? _settingsOptionsPreview;
    private CompactStyle? _settingsPreviewStyle;
    internal CollapsedShape SettingsCollapsedShape => Geometry(Settings, RenderStyle).Shape;
    internal double SettingsScale => PanelScales.Factor(Settings);

    internal void BeginSettingsPreview(bool expanded)
    {
        if (!_settingsPreview)
        {
            _previewWasExpanded = Expanded;
            _previewWasPinned = _interaction.HotkeyPinned;
            _previewExpansionPointer = _expansionPointer;
        }
        CancelShellMove();
        _settingsPreview = true; _settingsPreviewExpanded = expanded;
        _settingsPreviewStyle = Settings.Style;
        _expansionPointer = null;
        _interaction.Reset();
        if (expanded) _interaction.Open(PanelOpenSource.Programmatic);
        Expanded = expanded;
        _suppressed = false;
        if (!IsVisible) Show();
        Refresh(); RequestShellLayout(true);
        _pointerTimer.Start();
    }

    internal void EndSettingsPreview()
    {
        if (!_settingsPreview) return;
        _settingsPreview = false; _settingsPreviewStyle = null;
        _settingsOptionsPreview = null;
        _expansionPointer = _previewExpansionPointer;
        _interaction.Reset();
        if (_previewWasExpanded) _interaction.Open(_previewWasPinned ? PanelOpenSource.Hotkey : PanelOpenSource.Programmatic);
        Expanded = _previewWasExpanded;
        SetSuppressed(_externallySuppressed);
        if (!_suppressed) { Refresh(); RequestShellLayout(true); }
    }

    internal void SelectSettingsPreviewPage(string contributionId)
    {
        if (!_settingsPreview) BeginSettingsPreview(true);
        if (!Entries(BrimDeck.PluginContracts.ContributionKind.Page).Any(entry => entry.Contribution.Id == contributionId)) return;
        _page = contributionId;
        _settingsPreviewExpanded = true;
        _interaction.Open(PanelOpenSource.Programmatic);
        Expanded = true;
        RefreshContributions(); RequestShellLayout(true);
    }

    private DeckSettings ResolvePanelSettings()
    {
        var settings = _app.SettingsFor(_profile);
        if (!_settingsPreview || _settingsOptionsPreview is not { } preview) return settings;
        var draft = settings.Copy();
        var values = PluginSettings.Read(draft, preview.Plugin, Profile);
        foreach (var pair in preview.Patch) values[pair.Key] = pair.Value?.DeepClone();
        PluginSettings.Write(draft, preview.Plugin, Profile, values);
        return draft;
    }

    internal void PreviewRegisteredOptions(string contributionId, JsonObject? patch)
    {
        if (patch is null) _settingsOptionsPreview = null;
        else
        {
            var entry = _app.Plugins?.Contributions.FirstOrDefault(entry => entry.Contribution.Id == contributionId);
            if (entry is null) return;
            _settingsOptionsPreview = (entry.PluginId, (JsonObject)patch.DeepClone());
        }
        _resolvedSettings = null;
        Refresh(); RequestShellLayout();
    }

    internal bool TaskbarOn(ScreenEdge edge)
    {
        var (bounds, work, dpi) = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
        var area = new DipRect((work.Left - bounds.Left) / dpi, (work.Top - bounds.Top) / dpi, work.Width / dpi, work.Height / dpi);
        return CollapsedMove.HasTaskbar(edge, bounds.Width / dpi, bounds.Height / dpi, area);
    }

    internal (double OffsetMin, double OffsetMax, double TopMin, double TopMax, double WidthMin, double WidthMax)
        SettingsCollapsedRanges(CompactStyle style, double width, double height)
    {
        var native = WindowsHost.MonitorScreen(Monitor) ?? WindowsHost.PrimaryScreen();
        double dpi = native.Scale, scale = SettingsScale;
        var screen = new DipRect(0, 0, native.Bounds.Width / dpi, native.Bounds.Height / dpi);
        var work = new DipRect((native.Work.Left - native.Bounds.Left) / dpi, (native.Work.Top - native.Bounds.Top) / dpi,
            native.Work.Width / dpi, native.Work.Height / dpi);
        var geometry = Geometry(Settings, style);
        var monitor = style == CompactStyle.Capsule ? screen : geometry.Frame.Monitor;
        var area = style == CompactStyle.Capsule ? work : geometry.Frame.FromScreen(work);
        var (min, max) = CollapsedGeometry.WidthRange(style, monitor, area, scale);
        double surfaceHeight = CollapsedGeometry.SurfaceHeight(style, height, monitor, area, scale);
        min = Math.Min(max, Math.Max(min, CollapsedGeometry.SurfaceWidth(style, surfaceHeight, CompactRequiredContentWidth, scale)));
        var offset = CollapsedGeometry.OffsetXRange(style, width * scale, monitor, area);
        var top = style switch
        {
            CompactStyle.Capsule => CollapsedGeometry.CapsuleTopRange(surfaceHeight, monitor, area),
            CompactStyle.Line => CollapsedGeometry.LineTopRange(CollapsedGeometry.SnapToDevicePixels(CollapsedGeometry.RoundLineThickness(height) * scale, dpi), area),
            _ => (0d, 0d)
        };
        return (offset.Min, offset.Max, top.Item1, top.Item2, min / scale, max / scale);
    }
}

public partial class App
{
    private RegisteredPanelWindow? _settingsPanelPreview;
    internal void BeginSettingsPanelPreview(bool expanded)
    {
        var monitor = GlobalHotkeys.CursorMonitor();
        var panel = _registeredPanels.Values.FirstOrDefault(panel => panel.Monitor == monitor)
            ?? MainWindow as RegisteredPanelWindow;
        if (_settingsPanelPreview != panel) EndSettingsPanelPreview();
        _settingsPanelPreview = panel;
        panel?.BeginSettingsPreview(expanded);
    }
    internal void EndSettingsPanelPreview()
    {
        var panel = _settingsPanelPreview; _settingsPanelPreview = null;
        panel?.EndSettingsPreview();
    }
    internal void SelectSettingsPanelPreviewPage(string contributionId)
    {
        if (_settingsPanelPreview is null) BeginSettingsPanelPreview(true);
        _settingsPanelPreview?.SelectSettingsPreviewPage(contributionId);
    }
    internal void PreviewRegisteredOptions(string contributionId, JsonObject? patch)
    {
        if (patch is not null && _settingsPanelPreview is null) BeginSettingsPanelPreview(true);
        _settingsPanelPreview?.PreviewRegisteredOptions(contributionId, patch);
    }
}
