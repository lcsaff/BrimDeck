using BrimDeck.DesktopContracts;
namespace BrimDeck.Sync;
public sealed partial class ClipboardSyncPlugin:IDesktopSettingsNavigationSection
{
 public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.shelf","中转站","Shelf");
}
