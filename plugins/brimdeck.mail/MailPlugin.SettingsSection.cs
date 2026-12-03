using BrimDeck.DesktopContracts;
namespace BrimDeck.Mail;
public sealed partial class MailPlugin:IDesktopSettingsNavigationSection
{
 public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.notices","通知","Notices");
}
