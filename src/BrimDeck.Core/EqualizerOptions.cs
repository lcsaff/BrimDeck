namespace BrimDeck.Core;

public static class EqualizerOptions
{
    // The collapsed equalizer's bars (DeckSettings.EqualizerBars): 3 DIP wide, 5 DIP from one bar's left to the next at scale 1,
    // so the default four take 18 DIP.
    public const int DefaultBars = 4, MinimumBars = 3, MaximumBars = 20;
    public static int SafeBars(int bars) => Math.Clamp(bars, MinimumBars, MaximumBars);
}
