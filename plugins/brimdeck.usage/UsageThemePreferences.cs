using BrimDeck.Core;

namespace BrimDeck.Usage;

internal sealed class UsageThemePreferences : IThemePreferences
{
    public void Capture(DeckSettings settings, ThemeChoices row) =>
        row.Apps = settings.Apps.ToDictionary(app => app.InstanceId.ToString("N"), app =>
            new ThemeChoices.AppColors { Theme = app.ThemeColor, Warning = app.WarningColor, Critical = app.CriticalColor });

    public bool Restore(DeckSettings settings, ThemeChoices row)
    {
        if (!row.Contains(nameof(ThemeChoices.Apps))) return false;
        RestoreShared(settings, row, clearMissing: true);
        return true;
    }

    public void RestoreShared(DeckSettings settings, ThemeChoices row, bool clearMissing)
    {
        if (!row.Contains(nameof(ThemeChoices.Apps))) return;
        foreach (var app in settings.Apps)
        {
            if (!row.Apps.TryGetValue(app.InstanceId.ToString("N"), out var colors) && !clearMissing) continue;
            app.ThemeColor = colors?.Theme ?? ""; app.WarningColor = colors?.Warning ?? ""; app.CriticalColor = colors?.Critical ?? "";
        }
    }

    public void Match(DeckSettings settings, PanelPalette palette, PanelPalette? previous)
    {
        foreach (var app in settings.Apps) { app.ThemeColor = ""; app.WarningColor = ""; app.CriticalColor = ""; }
    }

    internal static void CarryAppChoices(DeckSettings settings, IReadOnlyList<AppEntry> previous)
    {
        foreach (var choices in settings.ThemeChoices.Values)
        {
            if (!choices.Contains(nameof(ThemeChoices.Apps))) continue;
            var left = previous.ToList();
            var apps = new Dictionary<string, ThemeChoices.AppColors>();
            foreach (var app in settings.Apps)
            {
                int at = left.FindIndex(old => old.QuotaSource == app.QuotaSource);
                if (at < 0) continue;
                if (choices.Apps.TryGetValue(left[at].InstanceId.ToString("N"), out var colors)) apps[app.InstanceId.ToString("N")] = colors;
                left.RemoveAt(at);
            }
            choices.Apps = apps;
        }
    }
}
