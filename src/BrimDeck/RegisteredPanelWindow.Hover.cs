using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.Native;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private Grid? _hoverFrames;
    private bool _hoverFrameShown;
    private readonly List<Rect> _hoverFrameAt = [];
    private Color _hoverFrameInk;
    private Brush? _hoverFill, _hoverStroke;
    private const int HoverFrameFade = 140, HoverFrameGlide = 160;
    private static double HoverSnap(double value, double dpi) => Math.Round(value * dpi, MidpointRounding.AwayFromZero) / dpi;
    private static void SetImmediate(Animatable target, DependencyProperty property, object value)
    { target.BeginAnimation(property, null); target.SetValue(property, value); }
    private static void SetImmediate(FrameworkElement target, DependencyProperty property, object value)
    { target.BeginAnimation(property, null); target.SetValue(property, value); }

    private (List<List<FrameworkElement>> Same, string? Page)? HoveredCompactPart(Point point)
    {
        bool column = Geometry(Settings, RenderStyle).Frame.Across && RenderStyle == CompactStyle.Notch;
        var surface = ResizeIslandBox();
        var parts = new List<(FrameworkElement View, string? Page, double Start, double End)>();
        var pages = Entries(ContributionKind.Page);
        foreach (var entry in Entries(ContributionKind.Compact))
        {
            // A leading item may remain visible when its owner's main region has zero width.
            if (!_viewElements.TryGetValue(entry.Contribution.Id, out var view)) continue;
            foreach (var hit in CompactHitElements(view))
            {
            if (!hit.IsVisible || hit.ActualWidth <= 0 || hit.ActualHeight <= 0) continue;
            Rect box;
            try { box = hit.TransformToAncestor(_shell.Stage).TransformBounds(new Rect(hit.RenderSize)); }
            catch (InvalidOperationException) { continue; }
            double start = Math.Max(column ? box.Top : box.Left, column ? surface.Y : surface.X);
            double end = Math.Min(column ? box.Bottom : box.Right, column ? surface.Bottom : surface.Right);
            if (end > start) parts.Add((hit, pages.FirstOrDefault(page => page.PluginId == entry.PluginId)?.Contribution.Id, start, end));
            }
        }
        parts.Sort((a,b) => a.Start.CompareTo(b.Start));
        int at = CollapsedHover.PartAt(parts.Select(part => (part.Start,part.End)).ToList(), column ? point.Y : point.X);
        if (at < 0) return null;
        string? chosen = parts[at].Page;
        var groups = new List<List<FrameworkElement>>();
        bool contiguous = false;
        foreach (var part in parts)
        {
            if (part.Page != chosen) { contiguous = false; continue; }
            if (!contiguous) groups.Add([]);
            groups[^1].Add(part.View); contiguous = true;
        }
        return (groups, chosen);
    }

    private bool TrackHoverFrame(Point cursor, bool allowed)
    {
        if (!allowed || Settings.DefaultPage != DefaultDeckPage.Hover || Expanded
            || PresentationSource.FromVisual(_shell.Stage) is null) { HideHoverFrame(); return false; }
        var point = _shell.Stage.PointFromScreen(cursor);
        var box = ResizeIslandBox();
        var approach = new Rect(box.X,box.Y,box.Width,box.Height);
        approach.Inflate(18,18);
        if (!approach.Contains(point) || !Topmost && WindowsHost.CoveredAt(this,cursor)) { HideHoverFrame(); return false; }
        if (HoveredCompactPart(point) is { Page: not null } found) ShowHoverFrame(found.Same);
        else HideHoverFrame();
        return true;
    }

    private void ShowHoverFrame(List<List<FrameworkElement>> groups)
    {
        double scale = CompactGeometry.SafeScale(Geometry(Settings, RenderStyle).Shape.Scale);
        // _shell.IslandContent stands upright: the row runs along its width, a side edge's column along its height. A frame spans the
        // surface's depth less an inset on either side, and its parts' length with half a gap on either side.
        double width = _shell.IslandContent.ActualWidth, height = _shell.IslandContent.ActualHeight;
        double inset = Math.Round(4 * scale), pad = CompactGeometry.Gap(scale) / 2;
        var inside = new Rect(inset, inset, Math.Max(0, width - 2 * inset), Math.Max(0, height - 2 * inset));
        var dpi = VisualTreeHelper.GetDpi(this);
        var frames = new List<Rect>();
        foreach (var group in groups)
        {
            var box = Rect.Empty;
            try { foreach (var element in group) box.Union(element.TransformToAncestor(_shell.IslandContent).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight))); }
            catch (InvalidOperationException) { continue; }
            if (box.IsEmpty) continue;
            var frame = Geometry(Settings, RenderStyle).Frame.Across && RenderStyle == CompactStyle.Notch
                ? new Rect(inside.Left, box.Top - pad, inside.Width, box.Height + 2 * pad)
                : new Rect(box.Left - pad, inside.Top, box.Width + 2 * pad, inside.Height);
            frame.Intersect(inside);
            if (frame.IsEmpty || frame.Width < 1 || frame.Height < 1) continue;
            frames.Add(new Rect(HoverSnap(frame.Left, dpi.DpiScaleX), HoverSnap(frame.Top, dpi.DpiScaleY), HoverSnap(frame.Width, dpi.DpiScaleX), HoverSnap(frame.Height, dpi.DpiScaleY)));
        }
        if (frames.Count == 0) { HideHoverFrame(); return; }

        if (_hoverFrames is null)
        {
            _hoverFrames = new Grid { IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Hidden };
            _shell.IslandContent.Children.Insert(_shell.IslandContent.Children.IndexOf(_shell.CompactHost) + 1, _hoverFrames);
        }
        var ink = _look.ColorOf("textPrimary");
        bool recolor = ink != _hoverFrameInk || _hoverFill is null;
        if (recolor)
        {
            _hoverFrameInk = ink;
            _hoverFill = Frozen(Color.FromArgb(0x1C, ink.R, ink.G, ink.B)); _hoverStroke = Frozen(Color.FromArgb(0x4A, ink.R, ink.G, ink.B));
        }
        Brush fill = _hoverFill!, edge = _hoverStroke!;
        while (_hoverFrames.Children.Count < frames.Count)
            _hoverFrames.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true, Background = fill, BorderBrush = edge,
            });
        // Square in a pixel-art theme, as every corner there is (Panel_look.Corner).
        double corner = _look.Corner(5 * scale);
        bool glide = _hoverFrameShown && Settings.Animations;
        for (int i = 0; i < _hoverFrames.Children.Count; i++)
        {
            var border = (Border)_hoverFrames.Children[i];
            if (i >= frames.Count) { border.Visibility = Visibility.Collapsed; continue; }
            if (recolor) { border.Background = fill; border.BorderBrush = edge; }
            var frame = frames[i];
            border.CornerRadius = new CornerRadius(Math.Min(corner, Math.Min(frame.Width, frame.Height) / 2));
            bool was = i < _hoverFrameAt.Count && border.Visibility == Visibility.Visible;
            border.Visibility = Visibility.Visible;
            if (was && _hoverFrameAt[i] == frame) continue;
            var margin = new Thickness(frame.Left, frame.Top, 0, 0);
            if (glide && was)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var span = TimeSpan.FromMilliseconds(HoverFrameGlide);
                border.BeginAnimation(MarginProperty, new ThicknessAnimation(margin, span) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
                border.BeginAnimation(WidthProperty, new DoubleAnimation(frame.Width, span) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
                border.BeginAnimation(HeightProperty, new DoubleAnimation(frame.Height, span) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                SetImmediate(border, MarginProperty, margin);
                SetImmediate(border, WidthProperty, frame.Width);
                SetImmediate(border, HeightProperty, frame.Height);
            }
        }
        _hoverFrameAt.Clear(); _hoverFrameAt.AddRange(frames);
        if (_hoverFrameShown) return;
        _hoverFrameShown = true;
        _hoverFrames.Visibility = Visibility.Visible;
        if (Settings.Animations) _hoverFrames.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(HoverFrameFade)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }, HandoffBehavior.SnapshotAndReplace);
        else SetImmediate(_hoverFrames, OpacityProperty, 1d);
    }

    // The frames fade out; shown again, they appear at their parts instead of gliding from where they were.
    private void HideHoverFrame()
    {
        if (!_hoverFrameShown || _hoverFrames is not { } frames) return;
        _hoverFrameShown = false; _hoverFrameAt.Clear();
        void Gone() { foreach (UIElement border in frames.Children) border.Visibility = Visibility.Collapsed; frames.Visibility = Visibility.Hidden; }
        if (!Settings.Animations) { SetImmediate(frames, OpacityProperty, 0d); Gone(); return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(HoverFrameFade)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => { if (!_hoverFrameShown) Gone(); };
        frames.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
