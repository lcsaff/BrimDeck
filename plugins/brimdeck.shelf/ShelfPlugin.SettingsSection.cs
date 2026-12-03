using BrimDeck.DesktopContracts;
namespace BrimDeck.Transfer;
public sealed partial class ShelfPlugin:IDesktopSettingsNavigationSection
{
 public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.shelf","中转站","Shelf");
}
