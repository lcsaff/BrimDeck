using System.Windows;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Usage;
public sealed partial class UsagePlugin:IDesktopNoticeMarkSource
{
    public FrameworkElement? CreateNoticeMark(Notice notice,DeckSettings settings,IPanelControls controls,double size,DesktopNoticeMarkSlot slot)
    {
        var mark=slot switch
        {
            DesktopNoticeMarkSlot.Island=>UsageQuotaNotices.IslandMark(notice,settings,controls,size),
            DesktopNoticeMarkSlot.Compact=>UsageQuotaNotices.StripMark(notice,settings,controls,size),
            DesktopNoticeMarkSlot.Page=>UsageQuotaNotices.PagePlate(notice,settings,controls,size),
            _=>null
        };
        if(mark is not null)System.Windows.Automation.AutomationProperties.SetAutomationId(mark,"usage.quota.notice.mark."+slot.ToString().ToLowerInvariant());
        return mark;
    }
}
