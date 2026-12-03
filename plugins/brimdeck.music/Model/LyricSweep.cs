namespace BrimDeck.Core;

// A word of a timed line (Karaoke): the second it is sung, how many characters of the line it covers, and how long it is
// sung (0 where the lyric does not say: the word then lasts until the next one). The words keep the order they are sung,
// so each lights up as its time passes.
public sealed record LyricWord(double Time, int Count, double Duration = 0);
// How far a word-timed line is sung at a time (Karaoke): the characters the words cover so far, how fast the sweep moves
// through them (characters a second), and the characters it covers when it comes to rest at the end of the word being sung,
// where it waits for the next. The rate and the rest let a lyric area carry the sweep on between a player's reports, which
// come four times a second (MusicMarquee), so a character lights up as it is sung rather than the line jumping word by word.
public readonly record struct LyricSweep(double Sung, double Rate, double Rest);
