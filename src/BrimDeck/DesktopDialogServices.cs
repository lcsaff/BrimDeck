using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

internal sealed class DesktopDialogServices : IDesktopDialogServices
{
    public DialogColors ApplyAppearance(Window window, SettingsTheme theme)
    {
        var palette = new SettingsPalette(SettingsPalette.IsDark(theme));
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/DialogResources.xaml", UriKind.Relative) });
        palette.Apply(window.Resources);
        window.Style = (Style)window.FindResource(typeof(Window));
        window.FontFamily = UI.PanelFont;
        window.Background = UI.Brush(palette.Surface);
        window.Foreground = UI.Brush(palette.Primary);
        Native.SettingsChrome.Apply(window);
        window.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(window, palette.Dark);
        return new(palette.Dark, palette.Primary, palette.Secondary, palette.Tertiary, palette.Accent,
            palette.Surface, palette.Inset, palette.Positive, palette.Negative);
    }
}
