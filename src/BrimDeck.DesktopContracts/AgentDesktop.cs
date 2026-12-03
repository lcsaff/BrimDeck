using BrimDeck.Core.Agents;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace BrimDeck.DesktopContracts;

// The optional notifications integration supplies the presentation of an ask. Session tracking,
// transcript reads and persisted history also work when the notifications package is absent.
public sealed record AgentEnvironment(string DataDirectory, Func<int> HistoryHours, Func<bool> KeepHistory,
    Action<NoticeInput> SessionStarted, Action<string> CloseAsk);

public interface IAgentSessions
{
    event Action? Changed;
    IReadOnlyList<AgentSession> All { get; }
    IReadOnlyList<AgentSession> Active { get; }
    void Forget(AgentSession session);
    void Clear();
}

public interface IAgentDesktop : IAgentSessions, INoticeMessageHandler
{
    AgentMomentLook? NoticeLook(Notice notice, DeckSettings settings) => null;
    void Bind(AgentEnvironment environment);
    IReadOnlyList<string> MissingHooks(IReadOnlyList<string> seen);
    void Restore(IEnumerable<AgentSession> sessions);
    void Answered(string? replaceId);
    AgentWait? PlanWait(NoticeMessage message, NoticeAppRule? rule, NoticeLevelStyles styles, int staySeconds);
}
