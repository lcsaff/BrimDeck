using System.Windows;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Mail;
public sealed partial class MailPlugin
{
 public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
 {
  if(contributionId != "brimdeck.mail.settings" || _environment is null || _center is null || _context is null)return null;
  var notices = _notices?.Invoke();
  _settingsNoticesEnabled = notices?.Enabled;
  return new MailSettingsView(request, _context, _environment, _center, notices, _noticeSettings?.Invoke(), ReadIcon);
 }
}
