using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class IslandNotice
    {
        private static readonly IEasingFunction FadeEase = Freeze(new BezierEase(.22, .8, .28, 1));
        private IDesktopIconSource? _iconSource;
        private bool _iconsBound;
        private TimeSpan _renderedAt;

        private Rect? CompactBounds(CompactPart part)
        {
            string? id = part switch
            {
                CompactPart.Rings => "brimdeck.usage.compact",
                CompactPart.Music => "brimdeck.music.compact",
                CompactPart.Monitor => "brimdeck.monitor.compact",
                CompactPart.Clock => "brimdeck.clock.compact",
                CompactPart.Transfer => "brimdeck.shelf.compact",
                CompactPart.Devices => "brimdeck.devices.compact",
                _ => null
            };
            return id is null ? null : _surface.CompactBounds(id);
        }

        private bool Dismiss()
        {
            if (_item is not { } item || _owner._presented is not { } current || current.Key != item.Key) return false;
            _owner.WithdrawPresentation();
            if (_owner.Hub.Find(current.Id) is { } notice)
            {
                _owner.EndWait(notice.Id, NoticeWaits.Dismissed);
                _owner.Hub.MarkViewed(notice.Id);
            }
            return true;
        }

        private void StartFrames()
        {
            if (_moving) return;
            _renderedAt = default;
            _moving = true;
            CompositionTarget.Rendering += RenderFrame;
        }

        private void StopFrames()
        {
            if (!_moving) return;
            _moving = false;
            CompositionTarget.Rendering -= RenderFrame;
        }

        private void RenderFrame(object? sender, EventArgs e)
        {
            if (e is RenderingEventArgs rendering)
            {
                if (rendering.RenderingTime == _renderedAt) return;
                _renderedAt = rendering.RenderingTime;
            }
            if (!Step(Eased.Now)) StopFrames();
        }

        private static bool CanOpen(Notice notice) =>
            notice.AppKey is WeChatRows.AppKey or FeishuBanners.AppKey or DingTalkPopups.AppKey ||
            notice.Origin == NoticeOrigin.Windows && notice.Capabilities.HasFlag(NoticeCapabilities.OpenApp) ||
            CanSendAction(notice) && notice.Actions.Any(action => action.Key == "default");

        private IReadOnlyList<NoticeAction> SenderButtons(Notice notice)
        {
            var actions = new List<NoticeAction>();
            if (_owner.CanAnswer(notice))
            {
                actions.Add(new("brimdeck.call.decline", Loc.T("挂断", "Decline")));
                if (_owner.CanAnswer(notice, true)) actions.Add(new("brimdeck.call.voice", Loc.T("语音接听", "Voice")));
                actions.Add(new("brimdeck.call.accept", Loc.T("接听", "Answer"), Primary: true));
            }
            actions.AddRange(notice.Actions.Where(action => action.Key != "default" &&
                (action.Kind != NoticeActionKind.Reply || CanSendAction(notice) || _owner._waiting.ContainsKey(notice.Id) ||
                    _owner._agentSamples.ContainsKey(notice.InstanceKey))));
            return actions;
        }

        private static bool TryCallAnswer(string key, out Native.CallAnswer answer)
        {
            answer = key switch
            {
                "brimdeck.call.decline" => Native.CallAnswer.Decline,
                "brimdeck.call.voice" => Native.CallAnswer.Voice,
                _ => Native.CallAnswer.Accept
            };
            return key is "brimdeck.call.decline" or "brimdeck.call.voice" or "brimdeck.call.accept";
        }

        private Color AccentFor(Notice notice)
        {
            Color? sampled = null;
            if (notice.IconRef is { } reference && _iconSource?.Handles(reference) == true)
                _iconSource.GetIcon(reference, out sampled);
            return NoticeAccent(notice, Settings, sampled);
        }

        private static FrameworkElement Round(ImageSource image, double size)
        {
            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            return new Ellipse { Width = size, Height = size, Fill = brush };
        }

        private BitmapSource? ReadIcon(string? reference)
        {
            if (reference is not { Length: > 0 }) return null;
            if (_iconSource?.Handles(reference) == true) return _iconSource.GetIcon(reference, out _);
            return _owner.ReadNoticeIcon(reference);
        }

        private void BindIcons()
        {
            var source = _desktop.Provider<IDesktopIconSource>();
            if (_iconsBound && ReferenceEquals(_iconSource, source)) return;
            UnbindIcons();
            _iconSource = source;
            if (source is not null) source.IconLoaded += IconSettled;
            _owner.NoticeIconLoaded += IconSettled;
            _iconsBound = true;
        }

        private void UnbindIcons()
        {
            if (_iconSource is not null) _iconSource.IconLoaded -= IconSettled;
            if (_iconsBound) _owner.NoticeIconLoaded -= IconSettled;
            _iconSource = null;
            _iconsBound = false;
        }

        private void IconSettled(string reference)
        {
            if (_closed || _leaving || _suspended || !IsVisible) return;
            if (Notice?.IconRef == reference || Notice?.Picture == reference ||
                AgentAsk(Notice) is var (harness, _) && reference == "agent:" + harness) BuildContent();
        }

    }

    private sealed record NoticeLook(Color Surface, Brush? Gradient, Brush? Pattern, Brush Rim, double RimWidth,
        Color Shadow, double ShadowBlur, double ShadowDepth, double ShadowOpacity,
        string Primary, string Secondary, string Tertiary, string Fill, string Hover, string Pressed,
        string Accent, string OnAccent, string Danger, bool Glow, bool HighContrast)
    {
        public static NoticeLook Current(IPanelControls controls, double dpi)
        {
            if (controls.HighContrast) return HighContrastLook();
            var palette = controls.Current;
            var effects = palette.Effects;
            Brush? gradient = effects.SurfaceGradient.Count >= 2 ? Spread(effects.SurfaceGradient, new Point(0, 1)) : null;
            Brush rim = effects.RimGradient.Count >= 2
                ? effects.Pixel > 0 ? new SolidColorBrush(ToColor(effects.RimGradient[0])) : Spread(effects.RimGradient, new Point(1, 0))
                : new SolidColorBrush(ToColor(palette["rim"]));
            rim.Freeze();
            return new(ToColor(palette["surface"]), gradient, Scanlines(palette, dpi), rim, effects.RimWidth,
                ToColor(palette["shadow"]), effects.ShadowBlur, effects.ShadowDepth, effects.ShadowOpacity,
                controls.Primary, controls.Secondary, controls.Tertiary, controls.Fill, controls.Hex("hover"),
                controls.Hex("pressed"), controls.Accent, controls.Hex("onAccent"), controls.Hex("danger"),
                effects.ShadowDepth <= 0 && effects.ShadowOpacity > 0, false);
        }

        public Color AppColor(Color color) => HighContrast ? SystemColors.HighlightColor :
            ToColor(new ThemeColor(color.A, color.R, color.G, color.B).EnsureContrast(
                new ThemeColor(Surface.A, Surface.R, Surface.G, Surface.B), PanelThemes.GraphicContrast));

        private static Color ToColor(ThemeColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);

        private static Brush Spread(IReadOnlyList<ThemeColor> colors, Point end)
        {
            var gradient = new LinearGradientBrush(new GradientStopCollection(colors.Select((color, i) =>
                new GradientStop(ToColor(color), (double)i / (colors.Count - 1)))), new Point(0, 0), end);
            gradient.Freeze();
            return gradient;
        }

        private static Brush? Scanlines(PanelPalette palette, double dpi)
        {
            double opacity = palette.Effects.Scanlines;
            if (opacity <= 0) return null;
            double pitch = Math.Max(2, Math.Round(3 * dpi)) / dpi, thickness = Math.Max(1, Math.Round(dpi)) / dpi;
            var line = ToColor(palette["textPrimary"]);
            line.A = (byte)Math.Round(255 * opacity);
            var tile = new DrawingGroup();
            tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, pitch, pitch))));
            tile.Children.Add(new GeometryDrawing(new SolidColorBrush(line), null, new RectangleGeometry(new Rect(0, 0, pitch, thickness))));
            var brush = new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, pitch, pitch),
                ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
            RenderOptions.SetCachingHint(brush, CachingHint.Cache);
            brush.Freeze();
            return brush;
        }

        private static NoticeLook HighContrastLook()
        {
            string text = SystemColors.WindowTextColor.ToString();
            return new(SystemColors.WindowColor, null, null, SystemColors.WindowTextBrush, 2, Colors.Transparent, 0, 0, 0,
                text, text, SystemColors.GrayTextColor.ToString(), SystemColors.ControlColor.ToString(),
                SystemColors.HighlightColor.ToString(), SystemColors.HighlightColor.ToString(),
                SystemColors.HighlightColor.ToString(), SystemColors.HighlightTextColor.ToString(), text, false, true);
        }
    }

    private static class OverlayNative
    {
        public static readonly double SystemScale = GetDpiForSystem() is var dpi and > 0 ? dpi / 96d : 1;
        public static void Configure(Window window, bool capturable)
        {
            var handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(MouseActivate);
            SetCapturable(window, capturable);
        }

        public static void SetCapturable(Window window, bool capturable)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == 0) return;
            long style = GetWindowLongPtr(handle, -20).ToInt64();
            long wanted = capturable ? style & ~0x08000000L : style | 0x08000000L;
            if (wanted != style) SetWindowLongPtr(handle, -20, new IntPtr(wanted));
        }

        public static void Move(Window window, int x, int y)
            => SetWindowPos(new WindowInteropHelper(window).Handle, 0, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);

        public static void Raise(Window window)
            => SetWindowPos(new WindowInteropHelper(window).Handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

        public static Point Cursor()
            => GetCursorPos(out var point) ? new Point(point.X, point.Y) : new Point(double.NegativeInfinity, double.NegativeInfinity);

        private static IntPtr MouseActivate(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != 0x0021) return IntPtr.Zero;
            handled = true;
            return new IntPtr(3); // MA_NOACTIVATE: deliver the click while retaining the existing keyboard focus.
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ScreenPoint { public int X, Y; }
        [DllImport("user32")] private static extern bool GetCursorPos(out ScreenPoint point);
        [DllImport("user32")] private static extern uint GetDpiForSystem();
        [DllImport("user32")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
        [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    }
}
