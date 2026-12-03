using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private sealed partial class MusicCompactPanel : IDesktopSurfaceBackdrop
    {
        private readonly MusicPageBackdrop _surfaceWash = new();
        private MusicPageLook? _washLook;
        private BitmapSource? _washCover;
        private Color? _washGlow;
        private bool _washRead;
        public FrameworkElement SurfaceBackdrop => _surfaceWash;

        internal void UpdateBackdrop(MediaTrack? track, BitmapSource? cover, DesktopViewRequest request)
        {
            _washLook ??= new(request);
            if (!_washRead || !ReferenceEquals(_washCover, cover))
            {
                _washRead = true; _washCover = cover;
                MusicVisuals.Accent(cover, out _, out _washGlow, _washLook);
            }
            _surfaceWash.Update(track, cover, _washGlow, _washLook,
                request.HighContrast ? MusicBackdrop.None : options.MusicCompactBackdrop,
                options.Animations && !request.HighContrast && SystemParameters.ClientAreaAnimation, compact: true);
        }
    }
}
