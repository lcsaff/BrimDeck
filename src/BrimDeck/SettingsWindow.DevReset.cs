using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private string ResetSettingsMessage(string pageId)
        => BrimDeck.Core.Loc.T("恢复此页的默认设置？","Restore this page's default settings?")
            +string.Concat(SettingsResetTargets(pageId).Select(target=>target.Provider.ResetWarning(target.Id,target.Group))
                .Where(warning=>!string.IsNullOrWhiteSpace(warning)).Distinct(StringComparer.Ordinal).Select(warning=>"\n\n"+warning));
    private IEnumerable<(string Id, string Group, IDesktopSettingsReset Provider)> SettingsResetTargets(string pageId)
    {
        if (_app.Plugins is not { } runtime) yield break;
        var direct = SettingsPages().FirstOrDefault(item => item.Page.Id == pageId);
        foreach (var item in runtime.Contributions.Where(item => item.Contribution.Kind == ContributionKind.Settings))
        {
            if (runtime.GetProvider<IDesktopSettingsReset>(item.Contribution.Id, item.Activation) is not { } provider) continue;
            var groups = RegistrationViews.SettingsPlacements(_app, item).Where(placement => placement.Page == pageId).Select(placement => placement.Group);
            if (direct?.Registration == item) groups = groups.Append(direct.Page.Group);
            foreach (string group in groups.Distinct(StringComparer.Ordinal))
                if (provider.CanResetSettings(item.Contribution.Id, group)) yield return (item.Contribution.Id, group, provider);
        }
    }

    internal bool ResetSettingsPage(string pageId, bool confirmed)
    {
        if (!confirmed) return false;
        var targets = SettingsResetTargets(pageId).ToArray();
        if (!CanResetCorePage(pageId) && targets.Length == 0) return false;
        string profile = _app.Settings.CurrentProfile.ToString();
        var palette = PanelTheme.Current;
        if (CanResetCorePage(pageId)) ResetCorePage(pageId, true);
        foreach (var target in targets) target.Provider.ResetSettings(target.Id, target.Group, profile, palette);
        ShowSettingsPage(pageId, scrollToTop: false);
        return true;
    }
}
