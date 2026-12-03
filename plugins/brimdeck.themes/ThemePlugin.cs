using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

namespace BrimDeck.Themes;

public sealed partial class ThemePlugin : IOfficialPlugin, IDesktopBinding, IDesktopViewFactory, IDesktopSettingsPlacement, IDesktopSettingsPages, IDesktopSettingsReset
{
    private const string SettingsId = "brimdeck.themes.settings";
    private IDesktopPlatform? _desktop;
    private CancellationToken _lifetime;

    public void Attach(IDesktopPlatform desktop) => _desktop = desktop;

    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request) =>
        contributionId == SettingsId && _desktop is { } desktop && !_lifetime.IsCancellationRequested
            ? new ThemeSettingsView(desktop, request, _lifetime).Build() : null;

    public IReadOnlyList<DesktopSettingsPlacement> SettingsPlacements(string contributionId) =>
        contributionId == SettingsId ? [new("settings.theme", "themes")] : [];

    public IReadOnlyList<DesktopSettingsPage> SettingsPages(string contributionId) => [];

    public void Activate(IPluginContext context)
    {
        _lifetime = context.Lifetime;
        context.Register(new(SettingsId, ContributionKind.Settings, "自定义面板主题", "Custom panel themes"));
        foreach (string id in new[] { "one-dark-pro", "github-dark", "github-light", "dracula", "night-owl",
            "island-holiday", "island-holiday-2", "pixel-blocks", "cyberpunk-edgerunners" })
        {
            var json = Encoding.UTF8.GetString(context.ReadResource($"Themes/{id}.json"));
            context.Register(new($"brimdeck.themes.{id}", ContributionKind.Theme, id, State: new JsonObject { ["id"] = id, ["json"] = json }));
        }
    }
}
