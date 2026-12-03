using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private void ThemesDev(RegisteredContribution[] registrations)
    {
        var mounted = registrations.Where(item => item.Contribution.Kind == ContributionKind.Settings
            && RegistrationViews.SettingsPlacements(_app, item).Any(placement => placement.Page == "settings.theme" && placement.Group == "themes")).ToArray();
        if (mounted.Length > 0)
        {
            var content = new StackPanel(); AddPlacedForms(content, mounted, "settings.theme", "themes"); Target.Children.Add(content);
            return;
        }
        // The base palettes remain usable without installing the optional theme editor/resources package.
        SectionTitle(Loc.T("基础", "Basics"));
        Target.Children.Add(new Border { Height = 1, Background = UI.Brush(Divider), Margin = new Thickness(0, 0, 0, 12) });
        var cards = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 18) };
        var themes = new[] { (PanelThemes.SystemId, Loc.T("跟随系统", "System"), PanelTheme.Find(PanelThemes.SystemId)) }
            .Concat(PanelThemes.BuiltIns.Where(theme => theme.Kind == PanelThemeKind.Basic).Select(theme => (theme.Id, theme.DisplayName, theme)));
        foreach (var (id, name, info) in themes)
        {
            var card = KeepPreview(new RadioButton { Style = (Style)FindResource("SettingsChoice"), Margin = new Thickness(6, 3, 6, 6),
                Content = DevCompactPreview.Theme(PanelThemes.Resolve(info)), Tag = name, GroupName = "PanelTheme", IsChecked = PanelThemes.NormalizeId(S.PanelTheme) == id });
            AutomationProperties.SetName(card, Loc.T("面板主题 ", "Panel theme ") + name);
            AutomationProperties.SetAutomationId(card, "panel-theme-" + id);
            card.Checked += (_, _) =>
            {
                if (PanelThemes.NormalizeId(S.PanelTheme) == id) return;
                ChangeDev(next => PanelThemes.SwitchTheme(next, next.PanelTheme, PanelTheme.Current, id, PanelThemes.Resolve(info)));
                _preview = true; _previewExpanded = true; _previewStyle = null;
                _app.BeginSettingsPanelPreview(expanded: true);
            };
            cards.Children.Add(card);
        }
        AutomationProperties.SetAutomationId(cards, nameof(S.PanelTheme));
        Target.Children.Add(cards);
    }
}
