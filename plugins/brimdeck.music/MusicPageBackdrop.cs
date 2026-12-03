using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BrimDeck.Core;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck.Music;

// The island hosts this wash under its content and clips it to the island's moving outline.
internal sealed class MusicPageBackdrop : Grid
{
    private static readonly DependencyProperty DesiredOpacityProperty = DependencyProperty.RegisterAttached("DesiredOpacity", typeof(double),
        typeof(MusicPageBackdrop), new PropertyMetadata(double.NaN));
    private readonly Image[] _covers = [new(), new()];
    private readonly Rectangle _scrim = new(), _glow = new();
    private BitmapSource? _lastCover;
    private MediaTrack? _track;
    private Color? _lastGlow, _pendingGlow;
    private bool _lastGlowCompact, _lastGlowDark;
    private int _front, _version;

    public MusicPageBackdrop()
    {
        IsHitTestVisible = false;
        Opacity = 0;
        ClipToBounds = true;
        foreach (var cover in _covers)
        {
            cover.Stretch = Stretch.UniformToFill;
            cover.Opacity = 0;
            RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.Linear);
            Children.Add(cover);
        }
        Children.Add(_scrim);
        Children.Add(_glow);
    }

    internal void Update(MediaTrack? track, BitmapSource? cover, Color? accent, MusicPageLook look, MusicBackdrop mode, bool animate,
        bool compact = false)
    {
        bool another = track is not null && (_track is null || _track.Id != track.Id || !MediaRouting.SameSong(_track, track) ||
            _track.SongId.Length > 0 && track.SongId.Length > 0 && _track.SongId != track.SongId);
        _track = track;
        if (another && cover is null)
        {
            _lastCover = null;
            _lastGlow = null;
            _pendingGlow = null;
            _version++;
            foreach (var image in _covers) { image.Source = null; SetOpacity(image, 0); }
            _glow.Fill = null;
        }
        if (track is not { State: not MediaState.Stopped } || mode == MusicBackdrop.None)
        {
            _version++;
            _pendingGlow = null;
            Fade(this, 0, animate);
            return;
        }
        if (mode == MusicBackdrop.Cover)
        {
            _version++;
            _pendingGlow = null;
            if (cover is not null && !ReferenceEquals(_lastCover, cover))
            {
                var old = _covers[_front];
                _front = 1 - _front;
                var incoming = _covers[_front];
                incoming.Source = MusicVisuals.CoverField(cover);
                _lastCover = cover;
                bool crossfade = animate && Opacity > .05 && old.Source is not null;
                Fade(incoming, 1, crossfade);
                Fade(old, 0, crossfade);
            }
            var surface = look.ColorOf("surface");
            surface.A = look.Current.IsDark ? (byte)150 : (byte)170;
            if (_scrim.Fill is not SolidColorBrush scrim || scrim.Color != surface)
            {
                scrim = new SolidColorBrush(surface);
                scrim.Freeze();
                _scrim.Fill = scrim;
            }
            _scrim.Visibility = _lastCover is null ? Visibility.Collapsed : Visibility.Visible;
            foreach (var image in _covers) image.Visibility = _scrim.Visibility;
            _glow.Visibility = Visibility.Collapsed;
            Fade(this, _lastCover is null ? 0 : 1, animate);
            return;
        }
        foreach (var image in _covers) image.Visibility = Visibility.Collapsed;
        _scrim.Visibility = Visibility.Collapsed;
        _glow.Visibility = Visibility.Visible;
        bool dark = look.Current.IsDark;
        if (accent is { } color && (color != _lastGlow || dark != _lastGlowDark || compact != _lastGlowCompact))
        {
            if (_pendingGlow == color) return;
            _pendingGlow = color;
            int version = ++_version;
            void Apply()
            {
                if (version != _version) return;
                _lastGlow = color;
                _lastGlowCompact = compact;
                _lastGlowDark = dark;
                _pendingGlow = null;
                _glow.Fill = MusicVisuals.CoverGlow(color, dark, compact);
                SetOpacity(this, 0);
                Fade(this, 1, animate);
            }
            if (_lastGlow is not null && Opacity > .05 && animate) Fade(this, 0, true, 160, Apply);
            else Apply();
            return;
        }
        Fade(this, _lastGlow is not null ? 1 : 0, animate);
    }

    private static void SetOpacity(UIElement element, double opacity)
    {
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = opacity;
        element.SetValue(DesiredOpacityProperty, opacity);
    }

    private static void Fade(UIElement element, double to, bool animate, double milliseconds = MusicPageMotion.Short, Action? complete = null)
    {
        if (animate && complete is null && (double)element.GetValue(DesiredOpacityProperty) == to) return;
        double from = element.Opacity;
        if (!animate || Math.Abs(from - to) < .02)
        {
            SetOpacity(element, to);
            complete?.Invoke();
            return;
        }
        SetOpacity(element, to);
        var animation = MusicPageMotion.Fade(from, to, milliseconds);
        animation.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        if (complete is not null) animation.Completed += (_, _) => complete();
        element.BeginAnimation(OpacityProperty, animation);
    }
}
