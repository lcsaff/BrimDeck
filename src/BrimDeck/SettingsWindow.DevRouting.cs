using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private sealed record SettingsRoute(RegisteredContribution Registration, DesktopSettingsPage Page);

    private SettingsRoute[] SettingsPages() => DescribeSettingsPages(_app);

    private static SettingsRoute[] DescribeSettingsPages(App app)
    {
        if (app.Plugins is not { } runtime) return [];
        var pages = new List<SettingsRoute>();
        foreach (var item in runtime.Contributions.Where(item => item.Contribution.Kind == ContributionKind.Settings))
        {
            var provider = runtime.GetProvider<IDesktopSettingsPages>(item.Contribution.Id, item.Activation);
            if (provider is not null)
            {
                try
                {
                    foreach (var page in provider.SettingsPages(item.Contribution.Id).Where(page => !string.IsNullOrWhiteSpace(page.Id)))
                        pages.Add(new(item, page));
                }
                catch (Exception error) when (error is not OutOfMemoryException) { runtime.ReportViewFailure(item.Contribution.Id, error); }
            }
            else
            {
                var aliases = app.OfficialCatalog.GetValueOrDefault(item.PluginId)?.Plugin?.SettingsAliases?
                    .Where(alias => alias.Value == item.Contribution.Id).Select(alias => alias.Key).ToArray() ?? [];
                pages.Add(new(item, new DesktopSettingsPage(item.Contribution.Id, item.Contribution.Title,
                    item.Contribution.TitleEn ?? item.Contribution.Title, "page", aliases)));
            }
        }
        int Order(SettingsRoute route)
        {
            int index = Array.FindIndex(LegacyPluginPageOrder, page => route.Page.LegacyAliases.Contains("legacy:" + page, StringComparer.Ordinal));
            return index < 0 ? int.MaxValue : index;
        }
        return pages.GroupBy(page => page.Page.Id, StringComparer.Ordinal).Select(group => group.First())
            .OrderBy(Order).ThenBy(page => page.Page.Id, StringComparer.Ordinal).ToArray();
    }

    // Called before the manifest's contribution-level aliases, which cannot distinguish multiple old pages in one contribution.
    internal static bool TryResolveRegisteredSettingsRoute(App app, string route, out string pageId, out string? controlId)
    {
        pageId = route; controlId = null;
        var pages = DescribeSettingsPages(app);
        var found = pages.FirstOrDefault(page => page.Page.Id == route || page.Page.LegacyAliases.Contains(route, StringComparer.Ordinal))
            ?? pages.FirstOrDefault(page => page.Registration.Contribution.Id == route);
        if (found is not null)
        {
            if (!found.Page.ShowInNavigation)
            {
                var placement = RegistrationViews.SettingsPlacements(app, found.Registration).FirstOrDefault(placement => placement.Group == found.Page.Group);
                if (placement is not null) { pageId = placement.Page; controlId = found.Registration.Contribution.Id; return true; }
            }
            pageId = found.Page.Id;
            return true;
        }
        var registration = app.Plugins?.Contributions.FirstOrDefault(item => item.Contribution.Id == route && item.Contribution.Kind == ContributionKind.Settings);
        if (registration is null) return false;
        var placements = RegistrationViews.SettingsPlacements(app, registration);
        var preferred = placements.FirstOrDefault(placement => placement.Group == app.Settings.Style.ToString().ToLowerInvariant()) ?? placements.FirstOrDefault();
        if (preferred is null) return false;
        pageId = preferred.Page; controlId = route;
        return true;
    }

    private static string SettingsPageTitle(SettingsRoute route) => Loc.IsEnglish ? route.Page.TitleEn : route.Page.Title;
}
