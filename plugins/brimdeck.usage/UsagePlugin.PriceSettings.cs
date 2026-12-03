using System.Windows;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Usage;
public sealed partial class UsagePlugin
{
    private FrameworkElement PriceSettingsView(IDesktopSettingsControls controls, DesktopViewRequest request)
        => new UsagePricesPage(Prices, Lifetime, () => Changed?.Invoke(), controls, controls.Font(BrimDeck.Core.UiFontRole.Panel)).Build();
}
