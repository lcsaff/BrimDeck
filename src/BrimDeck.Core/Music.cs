namespace BrimDeck.Core;

public enum MediaState { Stopped, Paused, Playing, Unknown }
public enum MediaRepeat { None, Track, List }
// Like adds the current song to the player's own liked songs, or removes it.
public enum MediaCommand { PlayPause, Previous, Next, Shuffle, Repeat, Like }
public sealed record MediaTrack
{
    public string Id { get; init; } = "";
    public string Source { get; init; } = "";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string SongId { get; init; } = "";
    public string EmbeddedLyrics { get; init; } = "";
    public string? CurrentLyric { get; init; }
    public TimeSpan? CurrentLyricStart { get; init; }
    public MediaState State { get; init; }
    public bool IsNeteaseLog { get; init; }
    public bool PreviousRestricted { get; init; }
    public bool PositionKnown { get; init; } = true;
    public bool TimelinePending { get; init; }
    public bool HasTimeline => PositionKnown && Duration > TimeSpan.Zero;
    public bool CanToggle { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanNext { get; init; }
    public bool CanSeek { get; init; }
    public bool CanShuffle { get; init; }
    public bool CanRepeat { get; init; }
    public bool Shuffle { get; init; }
    public MediaRepeat Repeat { get; init; }
    // Shuffle and repeat are independent switches with a button each (Apple Music), not one cycling playback mode.
    public bool SeparateModes { get; init; }
    // Only a player connection that both reports and changes the liked state offers it; Liked is meaningful only with CanLike.
    public bool CanLike { get; init; }
    public bool Liked { get; init; }
    public TimeSpan Start { get; init; }
    public TimeSpan End { get; init; }
    public TimeSpan MinSeek { get; init; }
    public TimeSpan MaxSeek { get; init; }
    public TimeSpan ReportedPosition { get; init; }
    public DateTimeOffset PositionAt { get; init; } = DateTimeOffset.UtcNow;
    public double Rate { get; init; } = 1;
    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
    public string SongKey => $"{Title}\n{Artist}\n{Album}\n{Math.Round(Duration.TotalSeconds)}";
    public string Caption => CaptionFor(MusicCaptionOrder.TitleArtist);
    public string CaptionFor(MusicCaptionOrder order)
    {
        if (string.IsNullOrWhiteSpace(Artist)) return Title;
        return order == MusicCaptionOrder.ArtistTitle ? $"{Artist} · {Title}" : $"{Title} · {Artist}";
    }
    public TimeSpan Position(DateTimeOffset now)
    {
        if (!HasTimeline) return TimeSpan.Zero;
        double elapsed = State == MediaState.Playing ? Math.Max(0, (now - PositionAt).TotalSeconds) * (double.IsFinite(Rate) ? Rate : 1) : 0;
        return TimeSpan.FromSeconds(Math.Clamp((ReportedPosition - Start).TotalSeconds + elapsed, 0, Duration.TotalSeconds));
    }
    public long SeekTicks(double fraction)
    {
        var target = Start + TimeSpan.FromSeconds(Duration.TotalSeconds * Math.Clamp(fraction, 0, 1));
        var min = MinSeek > Start ? MinSeek : Start;
        var max = MaxSeek > min && MaxSeek <= End ? MaxSeek : End;
        return Math.Clamp(target.Ticks, min.Ticks, Math.Max(min.Ticks, max.Ticks));
    }
}
