using System.Windows;

namespace BrimDeck.Usage;

// The existing XAML and host classes use the same inherited property as official plugin windows.
internal static class TextClarity
{
    public static readonly DependencyProperty ClearTypeProperty = DesktopContracts.TextClarity.ClearTypeProperty.AddOwner(typeof(TextClarity));
    public static bool GetClearType(DependencyObject element) => DesktopContracts.TextClarity.GetClearType(element);
    public static void SetClearType(DependencyObject element, bool value) => DesktopContracts.TextClarity.SetClearType(element, value);
    public static void Follow(FrameworkElement content, DependencyObject? from) => DesktopContracts.TextClarity.Follow(content, from);
}
