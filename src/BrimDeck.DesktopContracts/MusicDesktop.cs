using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace BrimDeck.DesktopContracts;

public sealed record MusicEnvironment(Dispatcher Dispatcher, string DataDirectory, Func<DeckSettings> Settings);
public sealed record SystemMusicTrack(Session Session, MediaTrack Track, BitmapSource? Cover);

public interface IMusicDesktop
{
    void Bind(MusicEnvironment environment);
    event Action? Changed;
    IReadOnlyList<SystemMusicTrack> Sessions { get; }
    Session? Preferred { get; }
    string? Error { get; }
    bool Monitoring { get; }
    bool Capturing { get; }
    Task AudioReleased { get; }
    void SetAudio(MediaAppOwner? owner, bool player, bool system, bool standIn);
    TimeSpan MeterLinger { set; }
    float Peak { get; }
    bool Levels(Span<double> levels, EqualizerMode mode);
    Task GestureAsync(MusicGestureAction action);
    Task<bool> SendAsync(Session session, MediaCommand command);
    Task<bool> SeekAsync(Session session, MediaTrack track, double fraction);
    Task<bool> ModeAsync(Session session, MediaTrack current, MusicPlaybackMode mode);
}
