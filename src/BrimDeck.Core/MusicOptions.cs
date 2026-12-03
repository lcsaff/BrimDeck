namespace BrimDeck.Core;

public enum MusicLyricsLayout { Stacked, Columns }

// Where the artist's column of the stacked layout sits when the cover is not shown: against the page's left edge or centred.
public enum MusicLyricsAlign { Left, Center }

// Backdrop behind the music surface: none (plain surface), a soft cover-tint glow, or the cover heavily blurred.
// None is last so saved Glow/Cover ordinals stay stable. Expanded and collapsed each have their own setting.
public enum MusicBackdrop { Glow, Cover, None }

// Order of the song name and artist in merged captions ("Title · Artist" or the reverse).
public enum MusicCaptionOrder { TitleArtist, ArtistTitle }

// Lookup state for the music page's lyric area when lyrics are enabled. Offline: none found, as no lyrics site could be reached.
public enum MusicLyricsState { Ready, Loading, None, Unavailable, Offline }

public enum MusicPlaybackMode { List, Track, Shuffle, Order }
