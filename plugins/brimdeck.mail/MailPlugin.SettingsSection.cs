using BrimDeck.DesktopContracts;
namespace BrimDeck.Mail;
public sealed partial class MailPlugin:IDesktopSettingsNavigationSection, IDesktopSettingsSearch
{
    public IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId) => contributionId == "brimdeck.mail.settings" ?
        [
            new(contributionId, "添加邮箱", "Add mailbox", "mail.addMailbox", "账户 邮件 account email")
        ] : [];

 public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.notices","通知","Notices");
}
