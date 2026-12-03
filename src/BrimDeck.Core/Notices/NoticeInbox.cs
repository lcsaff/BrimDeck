namespace BrimDeck.Core.Notices;

public enum NoticeReceipt { Accepted, Updated, Duplicate, Filtered }

// What Receive did. Present asks for the notice to be shown as it arrives; an update that only moves a task's progress
// does not, and refreshes a notice that is already shown instead.
public sealed record NoticeOutcome(NoticeReceipt Receipt, Notice? Notice, bool Present, string? Reason = null);

public interface INoticeInbox
{
    IReadOnlyList<Notice> Notices { get; }
    Notice? Find(string id);
    Notice? FindInstance(string instanceKey);
    void MarkViewed(string id);
}
