using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private static readonly TimeSpan TrackNoticeTime = TimeSpan.FromSeconds(4);
    private readonly TrackNoticeGate _trackNotice = new();
    private sealed record TrackNoticeContent(string Title, string Artist, BitmapSource? Cover);
    private readonly Dictionary<MusicCompactPanel, Action<bool>> _compactTrackTitles = [];
    private MediaTrack? _lastTrackForNotice;
    private TrackNoticeContent? _trackNoticeContent;
    private const string TrackPromptKey = "now-playing";

    private bool NeedsTrackNotices => _desktop is { } desktop && desktop.VisibleSettings.Any(settings => settings.MediaWanted)
        && desktop.VisibleSettings.Any(settings => settings.MusicTrackNotice && settings.Style != CompactStyle.Line);

    private void TrackNoticeChanged()
    {
        if (_desktop is not { } desktop || _disposed || desktop.Exiting) return;
        var selected = Playing(AvailableSessions());
        var track = selected?.Track;
        var previous = _lastTrackForNotice;
        _lastTrackForNotice = track;
        if (!NeedsTrackNotices) { _trackNotice.Disarm(); return; }
        var now = DateTimeOffset.UtcNow;
        if (track is not null && (previous is null || track.Id != previous.Id || !MediaRouting.SameSong(previous, track)))
        {
            if (previous is { Title.Length: > 0 }) _trackNotice.Arm(now); else _trackNotice.Disarm();
        }
        if (track is not { Title.Length: > 0 } || !_trackNotice.Observe(track, now)) return;
        _trackNoticeContent = new(track.Title, track.Artist, selected?.Cover);
        desktop.Present(new DesktopPrompt(TrackPromptKey, track.Title, track.Artist)
        {
            Duration = TrackNoticeTime,
            Priority = -1,
            VisibleOn = settings => settings.MusicTrackNotice && settings.Style != CompactStyle.Line,
            Presentation = (surface, token) => new TrackPrompt(this, desktop, surface, token)
        });
    }

    private void ClearTrackNotice(bool resetSource = true)
    {
        _trackNotice.Disarm();
        if (resetSource) _lastTrackForNotice = null;
        if (_trackNoticeContent is null) return;
        _trackNoticeContent = null;
        _desktop?.Withdraw(TrackPromptKey);
    }

    // A track cue uses the original still island surface: cover, title and artist, with no notice-only actions or light.
    private sealed class TrackPrompt : IDesktopPromptVisual
    {
        private readonly MusicPlugin _owner;
        private readonly IDesktopPlatform _desktop;
        private readonly IDesktopPromptSurface _surface;
        private readonly CancellationToken _token;
        private readonly Canvas _stage = new();
        private readonly Window _window;
        private readonly DispatcherTimer _hover;
        private Action<bool>? _showInPart;
        private Action? _stopScroll;
        private DesktopPromptGeometry? _lastGeometry;
        private bool _disposed, _retiring;
        private bool _underPointer;
        private int _generation;

        internal TrackPrompt(MusicPlugin owner, IDesktopPlatform desktop, IDesktopPromptSurface surface, CancellationToken token)
        {
            _owner = owner; _desktop = desktop; _surface = surface; _token = token;
            _window = new Window
            {
                Owner = surface.Owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true, ShowActivated = false, ShowInTaskbar = false, Topmost = true,
                Background = Brushes.Transparent, Content = _stage, Title = "BrimDeck music"
            };
            _window.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(_window).Handle;
                HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr _, int message, IntPtr _w, IntPtr _l, ref bool handled) =>
                {
                    if (message != 0x21) return IntPtr.Zero;
                    handled = true;
                    return new IntPtr(3);
                });
                SetWindowDisplayAffinity(hwnd, surface.Settings.WindowCapture ? 0u : 0x11u);
            };
            _hover = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(Math.Max(1, surface.Settings.OpenDelay)) };
            _hover.Tick += (_, _) => { _hover.Stop(); if (_stage.IsMouseOver) _surface.OpenPage(Page, null, false); };
            _window.MouseLeftButtonUp += (_, e) => { e.Handled = true; _surface.OpenPage(Page, null, false); };
            _stage.MouseEnter += (_, _) =>
            {
                _surface.SetLeaseHeld(true);
                if (!_underPointer && !_surface.Settings.ClickToExpand) _hover.Start();
            };
            _stage.MouseLeave += (_, _) => { _underPointer = false; _hover.Stop(); _surface.SetLeaseHeld(false); };
            surface.GeometryChanged += GeometryChanged;
            surface.Closed += Close;
        }

        public void Show()
        {
            if (_disposed || _token.IsCancellationRequested || _owner._trackNoticeContent is null) return;
            var geometry = _surface.Geometry;
            if (!CanShow(geometry)) return;
            _retiring = false;
            int generation = ++_generation;
            _stage.BeginAnimation(UIElement.OpacityProperty, null);
            if (_surface.Settings.MusicTrackNoticeInPart && _surface.Settings.MusicText != CompactMusicText.None)
            {
                _showInPart = _owner._compactTrackTitles.FirstOrDefault(entry => entry.Key.IsVisible &&
                    ReferenceEquals(Window.GetWindow(entry.Key), _surface.Owner)).Value;
                if (_showInPart is { } inline) { inline(true); return; }
            }
            void Present()
            {
                if (generation != _generation || _disposed || !CanShow(_surface.Geometry)) return;
                Render();
                if (!_window.IsVisible)
                {
                    new WindowInteropHelper(_window).EnsureHandle();
                    Place();
                    _window.Show();
                    _underPointer = _stage.IsMouseOver;
                }
                Place();
                _surface.SetCovered(true);
                _stage.Opacity = 1;
                if (_desktop.Presentation.Animates(_surface.Settings))
                    _stage.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
            }
            if (_window.IsVisible) Present(); else _surface.FadeCompact(Present);
        }

        public void Withdraw(bool immediate)
        {
            if (_disposed) return;
            int generation = ++_generation;
            _showInPart?.Invoke(false);
            _showInPart = null;
            _hover.Stop();
            _surface.SetLeaseHeld(false);
            if (!_window.IsVisible || immediate || !_desktop.Presentation.Animates(_surface.Settings)) { Close(); return; }
            _retiring = true;
            var fade = new DoubleAnimation(_stage.Opacity, 0, TimeSpan.FromMilliseconds(160));
            fade.Completed += (_, _) => { if (generation == _generation) Close(); };
            _stage.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        public void Dispose() { if (!_retiring) Close(); }

        private static bool CanShow(DesktopPromptGeometry geometry) => !geometry.Expanded && !geometry.Preview && !geometry.Suppressed && geometry.Shape.Style != CompactStyle.Line;

        private void GeometryChanged()
        {
            if (_disposed || _retiring) return;
            if (!CanShow(_surface.Geometry))
            {
                ++_generation;
                _showInPart?.Invoke(false);
                _showInPart = null;
                _hover.Stop();
                _stopScroll?.Invoke();
                _stopScroll = null;
                if (_window.IsVisible) _window.Hide();
                _surface.SetLeaseHeld(false);
                _surface.SetCovered(false, reveal: true);
                return;
            }
            if (_window.IsVisible && _lastGeometry != _surface.Geometry) { Render(); Place(); }
        }

        private void Close()
        {
            if (_disposed) return;
            _disposed = true;
            ++_generation;
            _surface.GeometryChanged -= GeometryChanged;
            _surface.Closed -= Close;
            _showInPart?.Invoke(false);
            _showInPart = null;
            _hover.Stop();
            _surface.SetCovered(false, reveal: true);
            _stage.Children.Clear();
            _stopScroll?.Invoke();
            _stopScroll = null;
            _window.Close();
        }

        private void Render()
        {
            if (_owner._trackNoticeContent is not { } cue) return;
            var geometry = _lastGeometry = _surface.Geometry;
            var shape = geometry.Shape;
            double along = shape.Surface.Width, depth = shape.Surface.Height, scale = shape.Scale;
            var edge = geometry.Frame;
            var (m11, m12, m21, m22) = edge.Matrix;
            var transform = new Matrix(m11, m12, m21, m22, 0, 0);
            var raw = new MatrixTransform(transform).TransformBounds(new Rect(0, 0, along, depth));
            transform.OffsetX = -raw.X;
            transform.OffsetY = -raw.Y;
            var outline = TrackOutline(along, depth, shape).CloneCurrentValue();
            outline.Transform = new MatrixTransform(transform);
            var outlinePath = new System.Windows.Shapes.Path { Data = outline };
            var look = _desktop.Palette(geometry.ProfileId);
            outlinePath.Fill = _desktop.Presentation.Brush(look.Hex("surface"));
            _stopScroll?.Invoke();
            _stopScroll = null;
            _stage.Children.Clear();
            _stage.Children.Add(outlinePath);
            _stage.Clip = outline;
            var words = new Canvas { Width = along, Height = depth, ClipToBounds = true };
            if (edge.Across) words.RenderTransform = new MatrixTransform(new Matrix(0, 1, -1, 0, depth, 0));
            _stage.Children.Add(words);
            var presentation = _desktop.Presentation;
            double available = Math.Max(0, along - 2 * shape.Inset);
            double cover = available >= 76 * scale ? CompactGeometry.Whole(20 * scale) : 0, gap = cover > 0 ? CompactGeometry.Whole(8 * scale) : 0;
            double room = Math.Max(0, available - cover - gap);
            var text = new TextBlock { FontFamily = presentation.PanelFont, FontSize = 12.5 * scale, TextWrapping = TextWrapping.NoWrap };
            text.Inlines.Add(new System.Windows.Documents.Run(cue.Title) { FontWeight = FontWeights.SemiBold, Foreground = presentation.Brush(look.Primary) });
            if (cue.Artist.Length > 0)
                text.Inlines.Add(new System.Windows.Documents.Run("  " + cue.Artist) { FontSize = 12 * scale, Foreground = presentation.Brush(look.Secondary) });
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double x = shape.Inset + Math.Max(0, (room - text.DesiredSize.Width) / 2);
            double middle = presentation.CompactMiddle(depth, geometry.Dpi);
            if (cover > 0)
            {
                var art = MusicVisuals.Cover(cue.Cover, cover, Math.Round(cover * .22), look: look);
                Canvas.SetLeft(art, x); Canvas.SetTop(art, middle - cover / 2);
                words.Children.Add(art);
            }
            x += cover + gap;
            var clip = new Canvas { Width = room, Height = depth, ClipToBounds = true, Children = { text } };
            Canvas.SetLeft(clip, x);
            words.Children.Add(clip);
            presentation.PlaceCompact(text, presentation.CompactAbove(middle, 12.5 * scale, geometry.Dpi));
            double travel = text.DesiredSize.Width - room;
            if (travel > 0)
                if (presentation.Animates(_surface.Settings)) Scroll(text, travel, scale);
                else { text.Width = room; text.TextTrimming = TextTrimming.CharacterEllipsis; }
            AutomationProperties.SetName(words, Loc.T("正在播放：", "Now playing: ") + cue.Title);
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        }

        private void Scroll(TextBlock line, double travel, double scale)
        {
            var move = new TranslateTransform();
            line.RenderTransform = move;
            bool stopped = false, atEnd = false;
            var rest = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            rest.Tick += (_, _) =>
            {
                rest.Stop();
                if (stopped) return;
                if (atEnd) { atEnd = false; move.X = 0; rest.Start(); return; }
                var carry = new DoubleAnimation(0, -travel, TimeSpan.FromSeconds(Math.Max(.01, travel / (32 * scale)))) { FillBehavior = FillBehavior.Stop };
                carry.Completed += (_, _) => { if (!stopped) { atEnd = true; rest.Start(); } };
                move.X = -travel;
                move.BeginAnimation(TranslateTransform.XProperty, carry);
            };
            rest.Start();
            _stopScroll = () => { stopped = true; rest.Stop(); move.BeginAnimation(TranslateTransform.XProperty, null); };
        }

        private static Geometry TrackOutline(double width, double height, CollapsedShape shape)
        {
            if (width <= 0 || height <= 0) return Geometry.Empty;
            if (shape.Style == CompactStyle.Capsule)
                return new RectangleGeometry(new Rect(0, 0, width, height), shape.BottomRadius, shape.BottomRadius);
            double shoulder = Math.Clamp(shape.Shoulder, 0, Math.Min(width / 4, height / 2));
            double shoulderDepth = shoulder * (7d / 16);
            double radius = Math.Clamp(shape.BottomRadius, 0, Math.Min((width - shoulder * 2) / 2, height / 2));
            const double k = .5522847498307936;
            var outline = new StreamGeometry();
            using (var path = outline.Open())
            {
                path.BeginFigure(new Point(0, 0), true, true);
                path.LineTo(new Point(width, 0), true, false);
                path.BezierTo(new Point(width - shoulder * .28, 0), new Point(width - shoulder * .64, 0),
                    new Point(width - shoulder * .82, shoulderDepth * .18), true, true);
                path.BezierTo(new Point(width - shoulder, shoulderDepth * .36), new Point(width - shoulder, shoulderDepth * .72),
                    new Point(width - shoulder, shoulderDepth), true, true);
                path.LineTo(new Point(width - shoulder, height - radius), true, false);
                path.BezierTo(new Point(width - shoulder, height - radius * (1 - k)), new Point(width - shoulder - radius * (1 - k), height),
                    new Point(width - shoulder - radius, height), true, true);
                path.LineTo(new Point(shoulder + radius, height), true, false);
                path.BezierTo(new Point(shoulder + radius * (1 - k), height), new Point(shoulder, height - radius * (1 - k)),
                    new Point(shoulder, height - radius), true, true);
                path.LineTo(new Point(shoulder, shoulderDepth), true, false);
                path.BezierTo(new Point(shoulder, shoulderDepth * .72), new Point(shoulder, shoulderDepth * .36),
                    new Point(shoulder * .82, shoulderDepth * .18), true, true);
                path.BezierTo(new Point(shoulder * .64, 0), new Point(shoulder * .28, 0), new Point(0, 0), true, true);
            }
            return outline;
        }

        private void Place()
        {
            var geometry = _surface.Geometry;
            var box = geometry.Frame.ToScreen(geometry.Shape.Surface);
            double dpi = geometry.Dpi;
            var hwnd = new WindowInteropHelper(_window).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, new IntPtr(-1), (int)Math.Round(geometry.MonitorPixels.X + box.X * dpi),
                (int)Math.Round(geometry.MonitorPixels.Y + box.Y * dpi), Math.Max(1, (int)Math.Round(box.Width * dpi)),
                Math.Max(1, (int)Math.Round(box.Height * dpi)), 0x0010);
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    }
}
