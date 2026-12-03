using BrimDeck.Core;

namespace BrimDeck.Themes;

public sealed partial class ThemePlugin
{
    public bool CanResetSettings(string contributionId, string group) => contributionId == SettingsId && group is "" or "themes";

    public void ResetSettings(string contributionId, string group, string? profileId, PanelPalette currentPalette)
    {
        if (!CanResetSettings(contributionId, group) || _desktop is not { } desktop) return;
        var settings = desktop.Profile(profileId).Copy();
        var defaults = new DeckSettings();
        var users = PanelThemes.LoadFolder(System.IO.Path.Combine(desktop.DataDirectory, "themes"));
        var previous = currentPalette;
        var palette = PanelThemes.Resolve(PanelThemes.Find(defaults.PanelTheme, previous.IsDark, users));
        // SettingsWindow.ResetPage(ThemePage): leave other themes' remembered choices intact.
        PanelThemes.SwitchTheme(settings, settings.PanelTheme, previous, defaults.PanelTheme, palette);
        settings.ClockStyle = defaults.ClockStyle;
        settings.ClockColor = defaults.ClockColor;
        settings.ClockCustomColor = defaults.ClockCustomColor;
        settings.ClockGradient = [.. palette.ClockGradients[0].Stops];
        PanelThemes.ApplyMatching(palette, settings);
        desktop.ApplyProfile(profileId, settings);
    }
}
