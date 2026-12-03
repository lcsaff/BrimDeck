using BrimDeck.Clock;
using BrimDeck.Core;
using BrimDeck.Usage;

internal static class ThemePreferenceFixture
{
    public static DeckSettings Install(DeckSettings settings)
    {
        settings.ActiveThemePreferences = static () => [new ClockThemePreferences(), new UsageThemePreferences()];
        return settings;
    }
}
